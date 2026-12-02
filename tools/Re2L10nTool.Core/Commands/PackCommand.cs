using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Re2L10nTool.Codecs;
using Re2L10nTool.Models;

namespace Re2L10nTool.Commands;

public static class PackCommand
{
    public static int RunDeploy(
        RepoPaths paths,
        string gameDir,
        bool rebuildDll,
        bool onlyChanged = true,
        IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        int v = ValidateCommand.Run(paths, log, gameDir);
        if (v != 0) return v;
        log.Info();
        return Run(paths, gameDir, deploy: true, onlyChanged: onlyChanged, rebuildDll: rebuildDll, log: log);
    }

    public static int BuildCppDll(RepoPaths paths, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        string project = Path.Combine(paths.PatchDir, "dinput8.vcxproj");
        if (!File.Exists(project))
        {
            log.Error($"[Build] Project not found: {project}");
            return 1;
        }

        try
        {
            string msbuild = FindMSBuild();
            log.Info($"[Build] {msbuild} -> {project} (Release|Win32)");
            var psi = new ProcessStartInfo(msbuild)
            {
                ArgumentList = { project, "-t:Rebuild", "-p:Configuration=Release", "-p:Platform=Win32",
                    "-nologo", "-verbosity:minimal" },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using var proc = new Process { StartInfo = psi };
            proc.OutputDataReceived += (_, e) => { if (e.Data is not null) log.Info(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) log.Error(e.Data); };
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            proc.WaitForExit();

            if (proc.ExitCode != 0)
            {
                log.Error($"[Build] MSBuild failed with exit code {proc.ExitCode}.");
                return proc.ExitCode;
            }
        }
        catch (Win32Exception ex)
        {
            log.Error($"[Build] Could not start the Visual Studio build tools: {ex.Message}");
            log.Error("[Build] Install the Desktop development with C++ workload (MSVC x86/x64 and Windows SDK).");
            return 1;
        }
        if (!File.Exists(paths.PatchDll))
        {
            log.Error($"[Build] Expected DLL not found: {paths.PatchDll}");
            return 1;
        }
        log.Info($"[Build] Built {paths.PatchDll}");
        return 0;
    }

    private static string FindMSBuild()
    {
        string vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (File.Exists(vswhere))
        {
            var psi = new ProcessStartInfo(vswhere)
            {
                ArgumentList = { "-latest", "-prerelease", "-products", "*", "-requires",
                    "Microsoft.Component.MSBuild", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                    "-find", @"MSBuild\Current\Bin\MSBuild.exe", "-utf8" },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi)!;
            string msbuild = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit();
            if (proc.ExitCode == 0 && File.Exists(msbuild)) return msbuild;
        }
        return "MSBuild.exe"; // Also supports a Visual Studio Developer Command Prompt.
    }

    public static int Run(
        RepoPaths paths,
        string gameDir,
        bool deploy,
        bool onlyChanged,
        bool rebuildDll,
        IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;

        if (!Directory.Exists(paths.L10nDir))
        {
            log.Error("[Pack] l10n/ directory not found. Run 'extract' first.");
            return 1;
        }

        string dllSrc = paths.PatchDll;
        if (rebuildDll || (deploy && !File.Exists(dllSrc)))
        {
            int rc = BuildCppDll(paths, log);
            if (rc != 0) return rc;
        }

        Directory.CreateDirectory(paths.DistDir);
        var produced = new List<(string RelPath, bool Changed)>();
        int totalErrors = 0;

        void Emit(string relPath, byte[] origBuf, byte[] packedBuf, List<string> errs, string label)
        {
            if (errs.Count > 0)
            {
                totalErrors += errs.Count;
                log.Error($"[Pack] ERROR in {label} ({errs.Count}):");
                foreach (string e in errs.Take(5)) log.Error($"  - {e}");
            }
            bool changed = !origBuf.AsSpan().SequenceEqual(packedBuf);
            if (!onlyChanged || changed)
            {
                string dst = Path.Combine(paths.DistDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.WriteAllBytes(dst, packedBuf);
                produced.Add((relPath, changed));
            }
        }

        // 1. TXR
        {
            string dir = Path.Combine(paths.L10nDir, "txr");
            int txrChanged = 0;
            foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var data = L10nJson.Read<TxrFileJson>(f)!;
                byte[] orig = RepoPaths.ReadStockFile(gameDir, data.File);
                var map = data.Entries.Where(e => !string.IsNullOrEmpty(e.Zh)).ToDictionary(e => e.Id, e => e.Zh);
                var (buf, errs) = TxrCodec.Repack(orig, map, sanitizeUntranslated: true);
                if (!orig.AsSpan().SequenceEqual(buf)) txrChanged++;
                Emit(data.File, orig, buf, errs, data.File);
            }
            log.Info($"  [TXR] Packed ({txrChanged} modified)");
        }

        // 2. HELP
        {
            var data = L10nJson.Read<HelpFileJson>(Path.Combine(paths.L10nDir, "help.json"))!;
            byte[] orig = RepoPaths.ReadStockFile(gameDir, data.File);
            var map = data.Entries.ToDictionary(e => e.Code);
            var (buf, errs) = ResTextCodec.RepackHelp(orig, map);
            Emit(data.File, orig, buf, errs, data.File);
            log.Info($"  [HELP] Packed (changed={!orig.AsSpan().SequenceEqual(buf)})");
        }

        // 3. TUTORIAL
        {
            string dir = Path.Combine(paths.L10nDir, "tutorial");
            int tutChanged = 0;
            foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var data = L10nJson.Read<TutorialFileJson>(f)!;
                byte[] orig = RepoPaths.ReadStockFile(gameDir, data.File);
                var map = data.Entries.Where(e => !string.IsNullOrEmpty(e.Zh)).ToDictionary(e => e.Id, e => e.Zh);
                var (buf, errs) = ResTextCodec.RepackTutorial(orig, map);
                if (!orig.AsSpan().SequenceEqual(buf)) tutChanged++;
                Emit(data.File, orig, buf, errs, data.File);
            }
            log.Info($"  [TUTORIAL] Packed ({tutChanged} modified)");
        }

        // 4. OPINION
        {
            var data = L10nJson.Read<OpinionFileJson>(Path.Combine(paths.L10nDir, "opinion.json"))!;
            byte[] orig = RepoPaths.ReadStockFile(gameDir, data.File);
            var map = data.Entries.Where(e => !string.IsNullOrEmpty(e.Zh)).ToDictionary(e => e.Id, e => e.Zh);
            var (buf, errs) = OpinionCodec.Repack(orig, map);
            Emit(data.File, orig, buf, errs, data.File);
            log.Info($"  [OPINION] Packed (changed={!orig.AsSpan().SequenceEqual(buf)})");
        }

        // 5. CREDITS
        {
            var data = L10nJson.Read<CreditsFileJson>(Path.Combine(paths.L10nDir, "credits.json"))!;
            byte[] orig = RepoPaths.ReadStockFile(gameDir, data.File);
            var map = data.Entries.Where(e => !string.IsNullOrEmpty(e.Zh)).ToDictionary(e => e.Id, e => e.Zh);
            var (buf, errs) = ResTextCodec.RepackCredits(orig, map);
            Emit(data.File, orig, buf, errs, data.File);
            log.Info($"  [CREDITS] Packed (changed={!orig.AsSpan().SequenceEqual(buf)})");
        }

        // 6. EXTRACTED_SCRIPT
        {
            var data = L10nJson.Read<ExtractedScriptFileJson>(Path.Combine(paths.L10nDir, "extracted_script.json"))!;
            byte[] orig = RepoPaths.ReadStockFile(gameDir, data.File);
            var map = data.Entries.Where(e => !string.IsNullOrEmpty(e.Zh)).ToDictionary(e => e.Idx, e => e.Zh);
            var (buf, errs) = ResTextCodec.RepackExtractedScript(orig, map, data.ExtraEntries, sanitizeUntranslated: true);
            Emit(data.File, orig, buf, errs, data.File);
            log.Info($"  [DIALOG] Packed (changed={!orig.AsSpan().SequenceEqual(buf)})");
        }

        // 7. STD.SET
        bool stdSetChanged;
        {
            string dir = Path.Combine(paths.L10nDir, "std_set");
            byte[] orig = RepoPaths.ReadStockFile(gameDir, "resource/STD.SET");
            var payloads = Directory.GetFiles(dir, "*.json")
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(f => L10nJson.Read<StdSetTableJson>(f)!)
                .ToList();
            var (buf, errs, patchedCount) = StdSetCodec.Repack(
                orig, payloads, sanitizeUntranslated: true, convertKeysToWin1252: true);
            stdSetChanged = !orig.AsSpan().SequenceEqual(buf);
            Emit("resource/STD.SET", orig, buf, errs, "resource/STD.SET");
            log.Info($"  [STD.SET] Packed ({patchedCount} cells patched, changed={stdSetChanged})");
        }

        // 8. DDS UI Textures (sparse overrides from l10n/dds/)
        totalErrors += DdsCommands.PackDdsIntoDist(paths, gameDir, onlyChanged, produced, log);

        if (totalErrors > 0)
        {
            log.Error($"\n[Pack] Aborted due to {totalErrors} error(s).");
            return 1;
        }

        // Stage runtime files into tools/dist/
        string codepageDst = Path.Combine(paths.DistDir, "resource", "CODEPAGE.RES");
        Directory.CreateDirectory(Path.GetDirectoryName(codepageDst)!);
        File.WriteAllBytes(codepageDst, Encoding.ASCII.GetBytes("Chinese_China.936\r\n936\r\n3\r\n81-fe\r\n"));

        string iniSrc = Path.Combine(paths.PatchDir, "assets", "re2_zh_cn.ini");
        if (File.Exists(iniSrc))
            File.Copy(iniSrc, Path.Combine(paths.DistDir, "re2_zh_cn.ini"), overwrite: true);

        if (File.Exists(dllSrc))
            File.Copy(dllSrc, Path.Combine(paths.DistDir, "dinput8.dll"), overwrite: true);

        log.Info($"\n[Pack] Done! Output written to: {paths.DistDir} ({produced.Count} resource files)");

        if (deploy)
        {
            string backupRoot = Path.Combine(gameDir, "_zh_cn_backup");
            int copied = 0;

            foreach (var (relPath, _) in produced)
            {
                string norm = relPath.Replace('/', Path.DirectorySeparatorChar);
                string targetPath = Path.Combine(gameDir, norm);
                string backupPath = Path.Combine(backupRoot, norm);

                if (!File.Exists(backupPath))
                {
                    byte[] stockBuf = RepoPaths.ReadStockFile(gameDir, relPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    File.WriteAllBytes(backupPath, stockBuf);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                File.Copy(Path.Combine(paths.DistDir, norm), targetPath, overwrite: true);
                copied++;
            }

            foreach (string runtimeRel in new[] { "dinput8.dll", "re2_zh_cn.ini", @"resource\CODEPAGE.RES" })
            {
                string src = Path.Combine(paths.DistDir, runtimeRel);
                if (File.Exists(src))
                    File.Copy(src, Path.Combine(gameDir, runtimeRel), overwrite: true);
            }

            if (stdSetChanged)
            {
                File.SetLastWriteTimeUtc(Path.Combine(gameDir, "resource", "STD.SET"), DateTime.UtcNow);
            }

            log.Info($"[Deploy] Deployed {copied} resource file(s) + runtime files to: {gameDir}");
            log.Info($"[Deploy] Original backups preserved in: {backupRoot}");
        }

        return 0;
    }
}
