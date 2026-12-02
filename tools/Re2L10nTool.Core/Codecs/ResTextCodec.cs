using System.Text;
using System.Text.RegularExpressions;
using Re2L10nTool.Models;

namespace Re2L10nTool.Codecs;

public static partial class ResTextCodec
{
    public const int DialogMaxBytes = 400;

    private static readonly byte[] CrLf = [(byte)'\r', (byte)'\n'];

    // ========================================================================
    // 1. resource/help.res
    // ========================================================================
    public sealed record HelpBlock(List<RawLine> Lines, RawLine SepLine);
    public sealed record HelpEntry(int BlockIdx, int StartLineInBlock, string Code, string EnTitle, string EnDesc);
    public sealed record HelpDoc(List<HelpBlock> Blocks, List<RawLine> Trailing, List<HelpEntry> Entries);

    public static HelpDoc ParseHelp(byte[] buf)
    {
        var lines = TextEncoding.SplitRawLines(buf);
        var blocks = new List<HelpBlock>();
        var cur = new List<RawLine>();

        foreach (var line in lines)
        {
            if (line.Raw.Length == 1 && line.Raw[0] == (byte)'~')
            {
                blocks.Add(new HelpBlock(cur, line));
                cur = [];
            }
            else
            {
                cur.Add(line);
            }
        }

        var entries = new List<HelpEntry>();
        for (int b = 0; b < blocks.Count; b++)
        {
            var ls = blocks[b].Lines;
            int start = 0;
            while (start < ls.Count && ls[start].Raw.Length == 0) start++;
            if (start + 1 >= ls.Count) continue;

            string code = Encoding.ASCII.GetString(ls[start].Raw);
            string enTitle = TextEncoding.DecodeWin1252(ls[start + 1].Raw);

            var descChunks = new List<byte[]>();
            for (int i = start + 2; i < ls.Count; i++)
            {
                if (i > start + 2) descChunks.Add([(byte)'\n']);
                descChunks.Add(ls[i].Raw);
            }
            string enDesc = TextEncoding.DecodeWin1252(TextEncoding.Concat(descChunks));
            entries.Add(new HelpEntry(b, start, code, enTitle, enDesc));
        }

        return new HelpDoc(blocks, cur, entries);
    }

    public static (byte[] Buffer, List<string> Errors) RepackHelp(
        byte[] origBuf,
        IReadOnlyDictionary<string, HelpEntryJson> byCode)
    {
        var doc = ParseHelp(origBuf);
        var byBlock = doc.Entries.ToDictionary(e => e.BlockIdx);
        var chunks = new List<byte[]>();
        var errors = new List<string>();

        for (int b = 0; b < doc.Blocks.Count; b++)
        {
            var blk = doc.Blocks[b];
            if (byBlock.TryGetValue(b, out var entry) && byCode.TryGetValue(entry.Code, out var tr) &&
                (!string.IsNullOrEmpty(tr.ZhTitle) || !string.IsNullOrEmpty(tr.ZhDesc)))
            {
                int start = entry.StartLineInBlock;
                byte[] eol = blk.Lines[start].Eol.Length > 0 ? blk.Lines[start].Eol : CrLf;

                for (int i = 0; i <= start; i++)
                {
                    chunks.Add(blk.Lines[i].Raw);
                    chunks.Add(blk.Lines[i].Eol);
                }

                if (!string.IsNullOrEmpty(tr.ZhTitle))
                {
                    var enc = TextEncoding.EncodeGbk(tr.ZhTitle);
                    if (enc.Errors.Count > 0) errors.Add($"{entry.Code}.zhTitle: non-GBK chars");
                    chunks.Add(enc.Bytes);
                    chunks.Add(blk.Lines[start + 1].Eol.Length > 0 ? blk.Lines[start + 1].Eol : eol);
                }
                else
                {
                    chunks.Add(blk.Lines[start + 1].Raw);
                    chunks.Add(blk.Lines[start + 1].Eol);
                }

                if (!string.IsNullOrEmpty(tr.ZhDesc))
                {
                    string eolStr = Encoding.ASCII.GetString(eol);
                    string norm = tr.ZhDesc.Replace("\r\n", "\n").Replace("\n", eolStr);
                    var enc = TextEncoding.EncodeGbk(norm);
                    if (enc.Errors.Count > 0) errors.Add($"{entry.Code}.zhDesc: non-GBK chars");
                    byte[] endEol = blk.Lines.Count > start + 2 && blk.Lines[^1].Eol.Length > 0
                        ? blk.Lines[^1].Eol
                        : eol;
                    chunks.Add(enc.Bytes);
                    chunks.Add(endEol);
                }
                else
                {
                    for (int i = start + 2; i < blk.Lines.Count; i++)
                    {
                        chunks.Add(blk.Lines[i].Raw);
                        chunks.Add(blk.Lines[i].Eol);
                    }
                }
            }
            else
            {
                foreach (var l in blk.Lines)
                {
                    chunks.Add(l.Raw);
                    chunks.Add(l.Eol);
                }
            }

            chunks.Add(blk.SepLine.Raw);
            chunks.Add(blk.SepLine.Eol);
        }

        foreach (var l in doc.Trailing)
        {
            chunks.Add(l.Raw);
            chunks.Add(l.Eol);
        }

        return (TextEncoding.Concat(chunks), errors);
    }

    // ========================================================================
    // 2. tutorial/tut01.res .. tut12.res
    // ========================================================================
    [GeneratedRegex(@"^\[(MESSAGE|POSITION|DIMENSION|HINT)\]")]
    private static partial Regex TutTagRegex();

    public sealed class TutSection
    {
        public string Tag { get; init; } = "";
        public byte[] TagBytes { get; init; } = [];
        public byte[] FirstLineRest { get; init; } = [];
        public byte[] FirstLineEol { get; init; } = [];
        public List<RawLine> ExtraLines { get; } = [];
        public List<RawLine> RawOnlyLines { get; } = [];
    }

    public sealed record TutEntry(string Id, string Tag, int SectionIdx, int ContentExtraEnd, string En);
    public sealed record TutDoc(List<TutSection> Sections, List<TutEntry> Entries);

    public static TutDoc ParseTutorial(byte[] buf)
    {
        var lines = TextEncoding.SplitRawLines(buf);
        var sections = new List<TutSection>();
        TutSection? cur = null;

        foreach (var line in lines)
        {
            string txt = TextEncoding.Latin1.GetString(line.Raw);
            var m = TutTagRegex().Match(txt);
            if (m.Success)
            {
                if (cur is not null) sections.Add(cur);
                string tag = m.Groups[1].Value;
                byte[] tagBytes = Encoding.ASCII.GetBytes($"[{tag}]");
                cur = new TutSection
                {
                    Tag = tag,
                    TagBytes = tagBytes,
                    FirstLineRest = line.Raw[tagBytes.Length..],
                    FirstLineEol = line.Eol,
                };
            }
            else if (cur is not null)
            {
                cur.ExtraLines.Add(line);
            }
            else
            {
                var rawSec = new TutSection { Tag = "__RAW__" };
                rawSec.RawOnlyLines.Add(line);
                sections.Add(rawSec);
            }
        }
        if (cur is not null) sections.Add(cur);

        var entries = new List<TutEntry>();
        int msgIdx = 0, hintIdx = 0;

        for (int s = 0; s < sections.Count; s++)
        {
            var sec = sections[s];
            if (sec.Tag is not ("MESSAGE" or "HINT")) continue;

            int contentExtraEnd = sec.ExtraLines.Count;
            while (contentExtraEnd > 0 && sec.ExtraLines[contentExtraEnd - 1].Raw.Length == 0)
                contentExtraEnd--;

            var parts = new List<byte[]> { sec.FirstLineRest };
            for (int i = 0; i < contentExtraEnd; i++)
            {
                parts.Add([(byte)'\n']);
                parts.Add(sec.ExtraLines[i].Raw);
            }
            string en = TextEncoding.DecodeWin1252(TextEncoding.Concat(parts));
            if (sec.Tag == "HINT" && string.IsNullOrWhiteSpace(en)) continue;

            string id = sec.Tag == "MESSAGE" ? $"msg_{++msgIdx}" : $"hint_{++hintIdx}";
            entries.Add(new TutEntry(id, sec.Tag, s, contentExtraEnd, en));
        }

        return new TutDoc(sections, entries);
    }

    public static (byte[] Buffer, List<string> Errors) RepackTutorial(
        byte[] origBuf,
        IReadOnlyDictionary<string, string> translationsById)
    {
        var doc = ParseTutorial(origBuf);
        var bySec = doc.Entries.ToDictionary(e => e.SectionIdx);
        var chunks = new List<byte[]>();
        var errors = new List<string>();

        for (int s = 0; s < doc.Sections.Count; s++)
        {
            var sec = doc.Sections[s];
            if (sec.Tag == "__RAW__")
            {
                foreach (var l in sec.RawOnlyLines) { chunks.Add(l.Raw); chunks.Add(l.Eol); }
                continue;
            }

            if (bySec.TryGetValue(s, out var entry) &&
                translationsById.TryGetValue(entry.Id, out string? zh) &&
                !string.IsNullOrEmpty(zh))
            {
                byte[] eol = sec.FirstLineEol.Length > 0 ? sec.FirstLineEol : CrLf;
                string eolStr = Encoding.ASCII.GetString(eol);
                string norm = zh.Replace("\r\n", "\n").Replace("\n", eolStr);
                var enc = TextEncoding.EncodeGbk(norm);
                if (enc.Errors.Count > 0) errors.Add($"{entry.Id}: non-GBK chars");

                chunks.Add(sec.TagBytes);
                chunks.Add(enc.Bytes);
                byte[] lastContentEol = entry.ContentExtraEnd > 0
                    ? sec.ExtraLines[entry.ContentExtraEnd - 1].Eol
                    : sec.FirstLineEol;
                chunks.Add(lastContentEol);

                for (int i = entry.ContentExtraEnd; i < sec.ExtraLines.Count; i++)
                {
                    chunks.Add(sec.ExtraLines[i].Raw);
                    chunks.Add(sec.ExtraLines[i].Eol);
                }
            }
            else
            {
                chunks.Add(sec.TagBytes);
                chunks.Add(sec.FirstLineRest);
                chunks.Add(sec.FirstLineEol);
                foreach (var l in sec.ExtraLines) { chunks.Add(l.Raw); chunks.Add(l.Eol); }
            }
        }

        return (TextEncoding.Concat(chunks), errors);
    }

    public static int CountHighlightUnderscores(string str) => str.Count(c => c == '_');

    // ========================================================================
    // 3. script/extracted/extracted_script.res + sscript.res missing dialogs
    // ========================================================================
    public sealed record DialogBlock(List<RawLine> Lines, RawLine SepLine);
    public sealed record DialogEntry(int Idx, int BlockIdx, string Scripts, string En, string? KeyHex, byte[] RawKey);
    public sealed record ExtractedScriptDoc(List<DialogBlock> Blocks, List<RawLine> Trailing, List<DialogEntry> Entries);

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex QuotedStringRegex();

    [GeneratedRegex(@"DIALOG\s*\(")]
    private static partial Regex DialogCallRegex();

    [GeneratedRegex(@"^\s*""[^""]{15,}""")]
    private static partial Regex StandaloneQuoteLineRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9_]+$")]
    private static partial Regex IdentifierOnlyRegex();

    public static ExtractedScriptDoc ParseExtractedScript(byte[] buf)
    {
        var lines = TextEncoding.SplitRawLines(buf);
        var blocks = new List<DialogBlock>();
        var cur = new List<RawLine>();

        foreach (var line in lines)
        {
            if (line.Raw.Length == 1 && line.Raw[0] == (byte)'~')
            {
                blocks.Add(new DialogBlock(cur, line));
                cur = [];
            }
            else
            {
                cur.Add(line);
            }
        }

        var entries = new List<DialogEntry>();
        for (int b = 0; b < blocks.Count; b++)
        {
            var ls = blocks[b].Lines;
            if (ls.Count < 3) continue;
            string scripts = Encoding.ASCII.GetString(ls[0].Raw);
            byte[] keyRaw = ls[1].Raw;
            string en = TextEncoding.DecodeWin1252(keyRaw);
            string? keyHex = TextEncoding.HasNonAsciiBytes(keyRaw)
                ? Convert.ToHexString(keyRaw).ToLowerInvariant()
                : null;
            entries.Add(new DialogEntry(entries.Count, b, scripts, en, keyHex, keyRaw));
        }

        return new ExtractedScriptDoc(blocks, cur, entries);
    }

    public static List<DialogEntryJson> FindMissingSscriptDialogs(byte[] sscriptBuf, ExtractedScriptDoc baseDoc)
    {
        var existingKeys = new HashSet<string>(baseDoc.Entries.Select(e => TextEncoding.Latin1.GetString(e.RawKey)));
        var archive = ResArchiveCodec.Parse(sscriptBuf);
        var missing = new Dictionary<string, (byte[] RawKey, HashSet<string> Scripts)>();
        var order = new List<string>();

        foreach (var ent in archive)
        {
            string txt = TextEncoding.Latin1.GetString(ent.Data);
            string[] lines = txt.Split(["\r\n", "\n"], StringSplitOptions.None);
            for (int li = 1; li < lines.Length; li++)
            {
                string l = lines[li];
                if (!DialogCallRegex().IsMatch(l) && !StandaloneQuoteLineRegex().IsMatch(l)) continue;
                foreach (Match m in QuotedStringRegex().Matches(l))
                {
                    string q = m.Groups[1].Value;
                    if (q.Length < 4 || IdentifierOnlyRegex().IsMatch(q)) continue;
                    if (existingKeys.Contains(q)) continue;
                    if (!missing.TryGetValue(q, out var info))
                    {
                        info = (TextEncoding.Latin1.GetBytes(q), new HashSet<string>());
                        missing[q] = info;
                        order.Add(q);
                    }
                    info.Scripts.Add(ent.Name);
                }
            }
        }

        var result = new List<DialogEntryJson>(order.Count);
        int idx = baseDoc.Entries.Count;
        foreach (string key in order)
        {
            var (rawKey, scripts) = missing[key];
            result.Add(new DialogEntryJson
            {
                Idx = idx++,
                Scripts = string.Join(", ", scripts),
                En = TextEncoding.DecodeWin1252(rawKey),
                Zh = "",
                KeyHex = TextEncoding.HasNonAsciiBytes(rawKey)
                    ? Convert.ToHexString(rawKey).ToLowerInvariant()
                    : null,
            });
        }
        return result;
    }

    public static (byte[] Buffer, List<string> Errors) RepackExtractedScript(
        byte[] origBuf,
        IReadOnlyDictionary<int, string> translationsByIdx,
        IReadOnlyList<DialogEntryJson>? extraEntries = null,
        bool sanitizeUntranslated = false)
    {
        var doc = ParseExtractedScript(origBuf);
        var byBlock = doc.Entries.ToDictionary(e => e.BlockIdx);
        var chunks = new List<byte[]>();
        var errors = new List<string>();

        for (int b = 0; b < doc.Blocks.Count; b++)
        {
            var blk = doc.Blocks[b];
            if (byBlock.TryGetValue(b, out var entry))
            {
                if (translationsByIdx.TryGetValue(entry.Idx, out string? zh) && !string.IsNullOrEmpty(zh))
                {
                    var enc = TextEncoding.EncodeGbk(zh);
                    if (enc.Errors.Count > 0)
                    {
                        errors.Add($"idx={entry.Idx}: non-GBK chars");
                    }
                    else if (enc.Bytes.Length > DialogMaxBytes)
                    {
                        errors.Add($"idx={entry.Idx}: GBK length {enc.Bytes.Length} > {DialogMaxBytes}");
                    }
                    else
                    {
                        chunks.Add(blk.Lines[0].Raw); chunks.Add(blk.Lines[0].Eol);
                        chunks.Add(blk.Lines[1].Raw); chunks.Add(blk.Lines[1].Eol);
                        chunks.Add(enc.Bytes);        chunks.Add(blk.Lines[2].Eol);
                        for (int k = 3; k < blk.Lines.Count; k++)
                        {
                            chunks.Add(blk.Lines[k].Raw); chunks.Add(blk.Lines[k].Eol);
                        }
                        chunks.Add(blk.SepLine.Raw); chunks.Add(blk.SepLine.Eol);
                        continue;
                    }
                }
                else if (sanitizeUntranslated && TextEncoding.HasNonAsciiBytes(blk.Lines[2].Raw))
                {
                    // Keep line 0 (scripts) & line 1 (exact lookup key) untouched; sanitize ONLY line 2 display!
                    byte[] safe = Encoding.ASCII.GetBytes(
                        TextEncoding.FoldLatinToAscii(TextEncoding.DecodeWin1252(blk.Lines[2].Raw)));
                    chunks.Add(blk.Lines[0].Raw); chunks.Add(blk.Lines[0].Eol);
                    chunks.Add(blk.Lines[1].Raw); chunks.Add(blk.Lines[1].Eol);
                    chunks.Add(safe);             chunks.Add(blk.Lines[2].Eol);
                    for (int k = 3; k < blk.Lines.Count; k++)
                    {
                        chunks.Add(blk.Lines[k].Raw); chunks.Add(blk.Lines[k].Eol);
                    }
                    chunks.Add(blk.SepLine.Raw); chunks.Add(blk.SepLine.Eol);
                    continue;
                }
            }

            foreach (var l in blk.Lines) { chunks.Add(l.Raw); chunks.Add(l.Eol); }
            chunks.Add(blk.SepLine.Raw); chunks.Add(blk.SepLine.Eol);
        }

        foreach (var l in doc.Trailing) { chunks.Add(l.Raw); chunks.Add(l.Eol); }

        if (extraEntries is not null)
        {
            byte[] tilde = [(byte)'~'];
            foreach (var ex in extraEntries)
            {
                if (string.IsNullOrEmpty(ex.Zh)) continue;
                var enc = TextEncoding.EncodeGbk(ex.Zh);
                if (enc.Errors.Count > 0)
                {
                    errors.Add($"extra idx={ex.Idx}: non-GBK chars");
                    continue;
                }
                if (enc.Bytes.Length > DialogMaxBytes)
                {
                    errors.Add($"extra idx={ex.Idx}: GBK length {enc.Bytes.Length} > {DialogMaxBytes}");
                    continue;
                }
                byte[] keyBuf = !string.IsNullOrEmpty(ex.KeyHex)
                    ? Convert.FromHexString(ex.KeyHex)
                    : TextEncoding.EncodeGbk(ex.En).Bytes;
                chunks.Add(Encoding.ASCII.GetBytes(ex.Scripts)); chunks.Add(CrLf);
                chunks.Add(keyBuf);                              chunks.Add(CrLf);
                chunks.Add(enc.Bytes);                           chunks.Add(CrLf);
                chunks.Add(tilde);                               chunks.Add(CrLf);
            }
        }

        return (TextEncoding.Concat(chunks), errors);
    }

    // ========================================================================
    // 4. resource/credits.res
    // ========================================================================
    [GeneratedRegex(@"^(\s*image_text[12]:)(.*)$")]
    private static partial Regex CreditsLineRegex();

    public sealed record CreditsEntry(string Id, int LineIdx, byte[] Prefix, string En);
    public sealed record CreditsDoc(List<RawLine> Lines, List<CreditsEntry> Entries);

    public static CreditsDoc ParseCredits(byte[] buf)
    {
        var lines = TextEncoding.SplitRawLines(buf);
        var entries = new List<CreditsEntry>();

        for (int i = 0; i < lines.Count; i++)
        {
            string txt = TextEncoding.Latin1.GetString(lines[i].Raw);
            var m = CreditsLineRegex().Match(txt);
            if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[2].Value))
            {
                int prefixLen = m.Groups[1].Length;
                entries.Add(new CreditsEntry(
                    $"line_{i}", i,
                    lines[i].Raw[..prefixLen],
                    TextEncoding.DecodeWin1252(lines[i].Raw[prefixLen..])));
            }
        }
        return new CreditsDoc(lines, entries);
    }

    public static (byte[] Buffer, List<string> Errors) RepackCredits(
        byte[] origBuf,
        IReadOnlyDictionary<string, string> translationsById)
    {
        var doc = ParseCredits(origBuf);
        var byLine = doc.Entries.ToDictionary(e => e.LineIdx);
        var chunks = new List<byte[]>();
        var errors = new List<string>();

        for (int i = 0; i < doc.Lines.Count; i++)
        {
            var l = doc.Lines[i];
            if (byLine.TryGetValue(i, out var e) &&
                translationsById.TryGetValue(e.Id, out string? zh) &&
                !string.IsNullOrEmpty(zh))
            {
                var enc = TextEncoding.EncodeGbk(zh);
                if (enc.Errors.Count > 0) errors.Add($"{e.Id}: non-GBK chars");
                chunks.Add(e.Prefix);
                chunks.Add(enc.Bytes);
                chunks.Add(l.Eol);
                continue;
            }
            chunks.Add(l.Raw);
            chunks.Add(l.Eol);
        }

        return (TextEncoding.Concat(chunks), errors);
    }
}
