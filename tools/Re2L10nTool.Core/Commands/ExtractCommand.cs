using Re2L10nTool.Codecs;
using Re2L10nTool.Models;

namespace Re2L10nTool.Commands;

public static class ExtractCommand
{
    public static int Run(RepoPaths paths, string gameDir, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        if (!File.Exists(Path.Combine(gameDir, "re2.exe")))
        {
            log.Error($"[Extract] re2.exe not found in: {gameDir}");
            return 1;
        }

        log.Info($"[Extract] Source game dir: {gameDir}");
        log.Info($"[Extract] Output l10n dir: {paths.L10nDir}");

        int fileCount = 0, entryCount = 0, preservedZh = 0;

        // 1. resource/t_*.txr
        var txrNames = Directory.GetFiles(Path.Combine(gameDir, "resource"), "*.txr")
            .Select(Path.GetFileName)
            .Where(n => n is not null)!
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (string name in txrNames!)
        {
            byte[] buf = File.ReadAllBytes(Path.Combine(gameDir, "resource", name));
            var doc = TxrCodec.Parse(buf);
            string outPath = Path.Combine(paths.L10nDir, "txr", Path.ChangeExtension(name, ".json"));
            var prev = L10nJson.Read<TxrFileJson>(outPath);
            var prevMap = prev?.Entries.ToDictionary(e => e.Id, e => e.Zh) ?? [];

            var entries = new List<TxrEntryJson>();
            foreach (var e in doc.Entries)
            {
                if (e.En.Length == 0) continue;
                string zh = prevMap.GetValueOrDefault(e.Id) ?? "";
                if (zh.Length > 0) preservedZh++;
                entries.Add(new TxrEntryJson { Id = e.Id, Section = e.Section, SubId = e.SubId, En = e.En, Zh = zh });
            }

            L10nJson.Write(outPath, new TxrFileJson { File = $"resource/{name}", Entries = entries });
            fileCount++;
            entryCount += entries.Count;
        }
        log.Info($"  [TXR] Extracted {txrNames.Count} files");

        // 2. resource/help.res
        {
            byte[] buf = File.ReadAllBytes(Path.Combine(gameDir, "resource", "help.res"));
            var doc = ResTextCodec.ParseHelp(buf);
            string outPath = Path.Combine(paths.L10nDir, "help.json");
            var prev = L10nJson.Read<HelpFileJson>(outPath);
            var prevMap = prev?.Entries.ToDictionary(e => e.Code) ?? [];

            var entries = new List<HelpEntryJson>();
            foreach (var e in doc.Entries)
            {
                prevMap.TryGetValue(e.Code, out var p);
                string zhT = p?.ZhTitle ?? "";
                string zhD = p?.ZhDesc ?? "";
                if (zhT.Length > 0 || zhD.Length > 0) preservedZh++;
                entries.Add(new HelpEntryJson
                {
                    Code = e.Code,
                    EnTitle = e.EnTitle,
                    ZhTitle = zhT,
                    EnDesc = e.EnDesc,
                    ZhDesc = zhD,
                });
            }

            L10nJson.Write(outPath, new HelpFileJson { File = "resource/help.res", Entries = entries });
            fileCount++;
            entryCount += entries.Count;
            log.Info($"  [HELP] Extracted {entries.Count} entries");
        }

        // 3. tutorial/tut01.res .. tut12.res
        var tutNames = Directory.GetFiles(Path.Combine(gameDir, "tutorial"), "*.res")
            .Select(Path.GetFileName)
            .Where(n => n is not null)!
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        int tutTotal = 0;
        foreach (string name in tutNames!)
        {
            byte[] buf = File.ReadAllBytes(Path.Combine(gameDir, "tutorial", name));
            var doc = ResTextCodec.ParseTutorial(buf);
            string outPath = Path.Combine(paths.L10nDir, "tutorial", Path.ChangeExtension(name, ".json"));
            var prev = L10nJson.Read<TutorialFileJson>(outPath);
            var prevMap = prev?.Entries.ToDictionary(e => e.Id, e => e.Zh) ?? [];

            var entries = new List<TutorialEntryJson>();
            foreach (var e in doc.Entries)
            {
                string zh = prevMap.GetValueOrDefault(e.Id) ?? "";
                if (zh.Length > 0) preservedZh++;
                entries.Add(new TutorialEntryJson { Id = e.Id, Tag = e.Tag, En = e.En, Zh = zh });
            }

            L10nJson.Write(outPath, new TutorialFileJson { File = $"tutorial/{name}", Entries = entries });
            fileCount++;
            entryCount += entries.Count;
            tutTotal += entries.Count;
        }
        log.Info($"  [TUTORIAL] Extracted {tutNames.Count} files ({tutTotal} entries)");

        // 4. resource/opinion.res
        {
            byte[] buf = File.ReadAllBytes(Path.Combine(gameDir, "resource", "opinion.res"));
            var parsed = OpinionCodec.Parse(buf);
            string outPath = Path.Combine(paths.L10nDir, "opinion.json");
            var prev = L10nJson.Read<OpinionFileJson>(outPath);
            var prevMap = prev?.Entries.ToDictionary(e => e.Id, e => e.Zh) ?? [];

            var entries = new List<OpinionEntryJson>();
            foreach (var e in parsed)
            {
                string zh = prevMap.GetValueOrDefault(e.Id) ?? "";
                if (zh.Length > 0) preservedZh++;
                entries.Add(new OpinionEntryJson
                {
                    Id = e.Id,
                    Level = e.Level,
                    MaxBytes = OpinionCodec.MaxBytes,
                    En = e.En,
                    Zh = zh,
                });
            }

            L10nJson.Write(outPath, new OpinionFileJson
            {
                File = "resource/opinion.res",
                MaxBytes = OpinionCodec.MaxBytes,
                Entries = entries,
            });
            fileCount++;
            entryCount += entries.Count;
            log.Info($"  [OPINION] Extracted {entries.Count} entries");
        }

        // 5. resource/credits.res
        {
            byte[] buf = File.ReadAllBytes(Path.Combine(gameDir, "resource", "credits.res"));
            var doc = ResTextCodec.ParseCredits(buf);
            string outPath = Path.Combine(paths.L10nDir, "credits.json");
            var prev = L10nJson.Read<CreditsFileJson>(outPath);
            var prevMap = prev?.Entries.ToDictionary(e => e.Id, e => e.Zh) ?? [];

            var entries = new List<CreditsEntryJson>();
            foreach (var e in doc.Entries)
            {
                string zh = prevMap.GetValueOrDefault(e.Id) ?? "";
                if (zh.Length > 0) preservedZh++;
                entries.Add(new CreditsEntryJson { Id = e.Id, En = e.En, Zh = zh });
            }

            L10nJson.Write(outPath, new CreditsFileJson { File = "resource/credits.res", Entries = entries });
            fileCount++;
            entryCount += entries.Count;
            log.Info($"  [CREDITS] Extracted {entries.Count} entries");
        }

        // 6. script/extracted/extracted_script.res + missing dialogs from sscript.res
        {
            byte[] extBuf = File.ReadAllBytes(Path.Combine(gameDir, "script", "extracted", "extracted_script.res"));
            byte[] ssBuf = File.ReadAllBytes(Path.Combine(gameDir, "resource", "sscript.res"));
            var baseDoc = ResTextCodec.ParseExtractedScript(extBuf);
            var extras = ResTextCodec.FindMissingSscriptDialogs(ssBuf, baseDoc);

            string outPath = Path.Combine(paths.L10nDir, "extracted_script.json");
            var prev = L10nJson.Read<ExtractedScriptFileJson>(outPath);
            var prevByIdx = prev?.Entries.ToDictionary(e => e.Idx, e => e.Zh) ?? [];
            var prevExtraByEn = prev?.ExtraEntries.ToDictionary(e => e.En, e => e.Zh) ?? [];

            var entries = new List<DialogEntryJson>(baseDoc.Entries.Count);
            foreach (var e in baseDoc.Entries)
            {
                string zh = prevByIdx.GetValueOrDefault(e.Idx) ?? "";
                if (zh.Length > 0) preservedZh++;
                entries.Add(new DialogEntryJson
                {
                    Idx = e.Idx,
                    Scripts = e.Scripts,
                    En = e.En,
                    Zh = zh,
                    KeyHex = e.KeyHex,
                });
            }

            foreach (var ex in extras)
            {
                string zh = prevExtraByEn.GetValueOrDefault(ex.En) ?? "";
                if (zh.Length > 0)
                {
                    ex.Zh = zh;
                    preservedZh++;
                }
            }

            L10nJson.Write(outPath, new ExtractedScriptFileJson
            {
                File = "script/extracted/extracted_script.res",
                MaxBytes = ResTextCodec.DialogMaxBytes,
                Entries = entries,
                ExtraEntries = extras,
            });
            fileCount++;
            entryCount += entries.Count + extras.Count;
            log.Info($"  [DIALOG] Extracted {entries.Count} base + {extras.Count} extra sscript entries");
        }

        // 7. resource/STD.SET
        {
            byte[] stdBuf = File.ReadAllBytes(Path.Combine(gameDir, "resource", "STD.SET"));
            var tables = StdSetCodec.Parse(stdBuf);
            int stdTotal = 0;

            foreach (var spec in StdSetCodec.Whitelist)
            {
                var data = StdSetCodec.ExtractTable(stdBuf, tables, spec);
                string outPath = Path.Combine(paths.L10nDir, "std_set", $"{spec.Table}.json");
                var prev = L10nJson.Read<StdSetTableJson>(outPath);
                var prevMap = prev?.Entries.ToDictionary(e => $"{e.Row}:{e.Col}", e => e.Zh) ?? [];

                foreach (var entry in data.Entries)
                {
                    string zh = prevMap.GetValueOrDefault($"{entry.Row}:{entry.Col}") ?? "";
                    if (zh.Length > 0)
                    {
                        entry.Zh = zh;
                        preservedZh++;
                    }
                }

                L10nJson.Write(outPath, data);
                fileCount++;
                entryCount += data.Entries.Count;
                stdTotal += data.Entries.Count;
            }
            log.Info($"  [STD.SET] Extracted {StdSetCodec.Whitelist.Length} tables ({stdTotal} display cells)");
        }

        log.Info($"\n[Extract] Done! Wrote {fileCount} UTF-8 JSON files ({entryCount} total entries, preserved {preservedZh} existing translations).");
        return 0;
    }
}
