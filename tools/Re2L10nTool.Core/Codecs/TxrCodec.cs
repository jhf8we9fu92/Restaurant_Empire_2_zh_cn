using System.Text;
using System.Text.RegularExpressions;

namespace Re2L10nTool.Codecs;

public sealed record TxrEntry(
    int LineIdx,
    int Id,
    string Section,
    int SubId,
    string En,
    byte[] RawPrefix,
    byte[] RawVal,
    bool NonAscii);

public sealed record TxrDocument(List<RawLine> Lines, int HashLineIdx, List<TxrEntry> Entries);

public static partial class TxrCodec
{
    [GeneratedRegex(@"%%|%(\d+(?:,\d+)?)?([a-zA-Z])(?:\{([^}]*)\})?")]
    private static partial Regex PlaceholderRegex();

    public static TxrDocument Parse(byte[] buf)
    {
        var lines = TextEncoding.SplitRawLines(buf);
        int hashIdx = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Raw.Length == 1 && lines[i].Raw[0] == (byte)'#')
            {
                hashIdx = i;
                break;
            }
        }
        if (hashIdx < 0)
            throw new InvalidDataException("Invalid .txr format: missing '#' separator line.");

        var entries = new List<TxrEntry>();
        Span<int> pipes = stackalloc int[3];
        for (int i = hashIdx + 1; i < lines.Count; i++)
        {
            byte[] raw = lines[i].Raw;
            if (raw.Length == 0) continue;

            int pCount = 0;
            for (int b = 0; b < raw.Length && pCount < 3; b++)
            {
                if (raw[b] == (byte)'|')
                    pipes[pCount++] = b;
            }
            if (pCount < 3) continue;

            string idStr = Encoding.ASCII.GetString(raw, 0, pipes[0]);
            if (!int.TryParse(idStr, out int id)) continue;

            string section = Encoding.ASCII.GetString(raw, pipes[0] + 1, pipes[1] - pipes[0] - 1);
            string subStr = Encoding.ASCII.GetString(raw, pipes[1] + 1, pipes[2] - pipes[1] - 1);
            if (!int.TryParse(subStr, out int subId)) continue;

            byte[] valBuf = raw[(pipes[2] + 1)..];
            entries.Add(new TxrEntry(
                i, id, section, subId,
                TextEncoding.DecodeWin1252(valBuf),
                raw[..(pipes[2] + 1)],
                valBuf,
                TextEncoding.HasNonAsciiBytes(valBuf)));
        }

        return new TxrDocument(lines, hashIdx, entries);
    }

    public static (byte[] Buffer, List<string> Errors) Repack(
        byte[] origBuf,
        IReadOnlyDictionary<int, string> translationsById,
        bool sanitizeUntranslated = false)
    {
        var doc = Parse(origBuf);
        var byLine = doc.Entries.ToDictionary(e => e.LineIdx);
        var chunks = new List<byte[]>(doc.Lines.Count * 3);
        var errors = new List<string>();

        for (int i = 0; i < doc.Lines.Count; i++)
        {
            var line = doc.Lines[i];
            if (byLine.TryGetValue(i, out var entry))
            {
                if (translationsById.TryGetValue(entry.Id, out string? zh) && !string.IsNullOrEmpty(zh))
                {
                    var enc = TextEncoding.EncodeGbk(zh);
                    if (enc.Errors.Count > 0)
                        errors.Add($"id={entry.Id}({entry.Section}|{entry.SubId}): non-GBK chars");
                    chunks.Add(entry.RawPrefix);
                    chunks.Add(enc.Bytes);
                    chunks.Add(line.Eol);
                    continue;
                }
                if (sanitizeUntranslated && entry.NonAscii)
                {
                    chunks.Add(entry.RawPrefix);
                    chunks.Add(Encoding.ASCII.GetBytes(TextEncoding.FoldLatinToAscii(entry.En)));
                    chunks.Add(line.Eol);
                    continue;
                }
            }
            chunks.Add(line.Raw);
            chunks.Add(line.Eol);
        }

        return (TextEncoding.Concat(chunks), errors);
    }

    public static List<string> ValidatePlaceholders(string en, string zh)
    {
        static Dictionary<string, int> Collect(string s)
        {
            var map = new Dictionary<string, int>();
            foreach (Match m in PlaceholderRegex().Matches(s))
            {
                if (m.Value == "%%") continue;
                string pos = m.Groups[1].Value;
                string type = m.Groups[2].Value;
                int choices = m.Groups[3].Success ? m.Groups[3].Value.Split('|').Length : 0;
                string sig = $"{pos}:{type}:{choices}";
                map[sig] = map.GetValueOrDefault(sig) + 1;
            }
            return map;
        }

        var em = Collect(en);
        var zm = Collect(zh);
        var issues = new List<string>();
        foreach (string key in em.Keys.Union(zm.Keys))
        {
            int ec = em.GetValueOrDefault(key);
            int zc = zm.GetValueOrDefault(key);
            if (ec != zc)
                issues.Add($"Placeholder mismatch '{key}': expected {ec}, got {zc}");
        }
        return issues;
    }
}
