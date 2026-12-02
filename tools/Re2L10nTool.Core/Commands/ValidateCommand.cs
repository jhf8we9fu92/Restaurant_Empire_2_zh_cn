using Re2L10nTool.Codecs;
using Re2L10nTool.Models;

namespace Re2L10nTool.Commands;

public static class ValidateCommand
{
    private sealed record Issue(string File, string Loc, string Message);
    private sealed record GroupStat(string Group, int Done, int Total);

    public static int Run(RepoPaths paths, IToolLogger? log = null, string? gameDir = null)
    {
        log ??= ConsoleToolLogger.Instance;
        if (!Directory.Exists(paths.L10nDir))
        {
            log.Error("[Validate] l10n/ directory not found. Run 'extract' first.");
            return 1;
        }

        var issues = new List<Issue>();
        var summary = new List<GroupStat>();

        void CheckGbk(string file, string loc, string zh, int maxBytes = 0, bool singleLine = true)
        {
            if (singleLine && (zh.Contains('\r') || zh.Contains('\n')))
                issues.Add(new Issue(file, loc, "Contains unexpected newline in single-line field"));

            var enc = TextEncoding.EncodeGbk(zh);
            if (enc.Errors.Count > 0)
            {
                string desc = string.Join(", ", enc.Errors.Select(e => $"'{e.Char}'({e.CodePoint})"));
                issues.Add(new Issue(file, loc, $"Non-GBK character(s): {desc}"));
            }
            if (maxBytes > 0 && enc.Bytes.Length > maxBytes)
            {
                string preview = zh.Length > 40 ? zh[..40] : zh;
                issues.Add(new Issue(file, loc, $"GBK byte length {enc.Bytes.Length} exceeds limit {maxBytes}: \"{preview}\""));
            }
        }

        // 1. TXR
        {
            string dir = Path.Combine(paths.L10nDir, "txr");
            int total = 0, done = 0;
            foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string fname = Path.GetFileName(f);
                var data = L10nJson.Read<TxrFileJson>(f)!;
                foreach (var e in data.Entries)
                {
                    total++;
                    if (string.IsNullOrEmpty(e.Zh)) continue;
                    done++;
                    string loc = $"id={e.Id}({e.Section}|{e.SubId})";
                    CheckGbk($"txr/{fname}", loc, e.Zh, singleLine: true);
                    foreach (string pi in TxrCodec.ValidatePlaceholders(e.En, e.Zh))
                        issues.Add(new Issue($"txr/{fname}", loc, pi));
                }
            }
            summary.Add(new GroupStat("TXR UI文本 (27文件)", done, total));
        }

        // 2. HELP
        {
            var data = L10nJson.Read<HelpFileJson>(Path.Combine(paths.L10nDir, "help.json"))!;
            int total = 0, done = 0;
            foreach (var e in data.Entries)
            {
                total++;
                if (!string.IsNullOrEmpty(e.ZhTitle) || !string.IsNullOrEmpty(e.ZhDesc)) done++;
                if (!string.IsNullOrEmpty(e.ZhTitle))
                    CheckGbk("help.json", $"{e.Code}.title", e.ZhTitle, singleLine: true);
                if (!string.IsNullOrEmpty(e.ZhDesc))
                    CheckGbk("help.json", $"{e.Code}.desc", e.ZhDesc, singleLine: false);
            }
            summary.Add(new GroupStat("HELP 悬停帮助", done, total));
        }

        // 3. TUTORIAL
        {
            string dir = Path.Combine(paths.L10nDir, "tutorial");
            int total = 0, done = 0;
            foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string fname = Path.GetFileName(f);
                var data = L10nJson.Read<TutorialFileJson>(f)!;
                foreach (var e in data.Entries)
                {
                    total++;
                    if (string.IsNullOrEmpty(e.Zh)) continue;
                    done++;
                    CheckGbk($"tutorial/{fname}", e.Id, e.Zh, singleLine: false);
                    int uc = ResTextCodec.CountHighlightUnderscores(e.Zh);
                    if (uc % 2 != 0)
                        issues.Add(new Issue($"tutorial/{fname}", e.Id, $"Unpaired '_' highlight tag (count={uc})"));
                }
            }
            summary.Add(new GroupStat("TUTORIAL 教学 (12文件)", done, total));
        }

        // 4. OPINION
        {
            var data = L10nJson.Read<OpinionFileJson>(Path.Combine(paths.L10nDir, "opinion.json"))!;
            int total = 0, done = 0;
            foreach (var e in data.Entries)
            {
                total++;
                if (string.IsNullOrEmpty(e.Zh)) continue;
                done++;
                CheckGbk("opinion.json", e.Id, e.Zh, maxBytes: OpinionCodec.MaxBytes, singleLine: true);
            }
            summary.Add(new GroupStat("OPINION 顾客评价", done, total));
        }

        // 5. CREDITS
        {
            var data = L10nJson.Read<CreditsFileJson>(Path.Combine(paths.L10nDir, "credits.json"))!;
            int total = 0, done = 0;
            foreach (var e in data.Entries)
            {
                total++;
                if (string.IsNullOrEmpty(e.Zh)) continue;
                done++;
                CheckGbk("credits.json", e.Id, e.Zh, singleLine: true);
            }
            summary.Add(new GroupStat("CREDITS 制作名单", done, total));
        }

        // 6. EXTRACTED_SCRIPT
        {
            var data = L10nJson.Read<ExtractedScriptFileJson>(Path.Combine(paths.L10nDir, "extracted_script.json"))!;
            int total = 0, done = 0;
            foreach (var e in data.Entries.Concat(data.ExtraEntries))
            {
                total++;
                if (string.IsNullOrEmpty(e.Zh)) continue;
                done++;
                CheckGbk("extracted_script.json", $"idx={e.Idx}", e.Zh,
                    maxBytes: ResTextCodec.DialogMaxBytes, singleLine: true);
            }
            summary.Add(new GroupStat("DIALOG 剧情对话", done, total));
        }

        // 7. STD.SET
        {
            string dir = Path.Combine(paths.L10nDir, "std_set");
            var catStats = new Dictionary<string, (int Done, int Total, int Tables)>();
            foreach (string f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string fname = Path.GetFileName(f);
                var data = L10nJson.Read<StdSetTableJson>(f)!;
                string cat = string.IsNullOrEmpty(data.Category) ? "other" : data.Category;
                catStats.TryGetValue(cat, out var st);
                st.Tables++;
                foreach (var e in data.Entries)
                {
                    st.Total++;
                    if (string.IsNullOrEmpty(e.Zh)) continue;
                    st.Done++;
                    CheckGbk($"std_set/{fname}", $"r{e.Row}.{e.Col}({e.Key})", e.Zh,
                        maxBytes: e.MaxBytes, singleLine: true);
                }
                catStats[cat] = st;
            }
            foreach (var (cat, st) in catStats.OrderBy(kv => kv.Key))
                summary.Add(new GroupStat($"STD.SET [{cat}] ({st.Tables}表)", st.Done, st.Total));
        }

        // 8. DDS UI Overrides (if l10n/dds exists)
        int ddsAtlases = 0, ddsOverrides = 0;
        {
            var ddsIssues = new List<(string File, string Loc, string Message)>();
            DdsCommands.ValidateDds(paths, gameDir ?? RepoPaths.DefaultGameDir, ddsIssues, out ddsAtlases, out ddsOverrides);
            foreach (var (f, loc, msg) in ddsIssues)
                issues.Add(new Issue(f, loc, msg));
        }

        log.Info("=== Localization Progress Summary ===");
        int grandTotal = 0, grandDone = 0;
        foreach (var s in summary)
        {
            grandTotal += s.Total;
            grandDone += s.Done;
            double pct = s.Total > 0 ? 100.0 * s.Done / s.Total : 100.0;
            log.Info($"  {s.Group,-28} {s.Done,5} / {s.Total,5} ({pct,5:F1}%)");
        }
        double gPct = grandTotal > 0 ? 100.0 * grandDone / grandTotal : 0.0;
        log.Info($"  {"TOTAL",-28} {grandDone,5} / {grandTotal,5} ({gPct,5:F1}%)");
        if (ddsAtlases > 0 || ddsOverrides > 0)
            log.Info($"  {"DDS UI贴图覆盖",-28} {ddsAtlases,5} 图集 / {ddsOverrides} 切片");

        if (issues.Count > 0)
        {
            log.Error($"\n[Validate] FAILED with {issues.Count} issue(s):");
            foreach (var i in issues.Take(50))
                log.Error($"  - [{i.File}] {i.Loc}: {i.Message}");
            if (issues.Count > 50)
                log.Error($"  ... and {issues.Count - 50} more.");
            return 1;
        }

        log.Info("\n[Validate] PASS: 0 errors.");
        return 0;
    }
}
