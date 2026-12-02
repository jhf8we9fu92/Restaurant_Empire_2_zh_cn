using System.Globalization;
using System.Text;

namespace Re2L10nTool.Codecs;

public readonly record struct RawLine(byte[] Raw, byte[] Eol);
public readonly record struct GbkEncodeError(int Index, string Char, string CodePoint);
public readonly record struct GbkEncodeResult(byte[] Bytes, List<GbkEncodeError> Errors);

public static class TextEncoding
{
    public static readonly Encoding GbkStrict;
    public static readonly Encoding GbkLenient;
    public static readonly Encoding Win1252;
    public static readonly Encoding Cp850;
    public static readonly Encoding Latin1 = Encoding.Latin1;

    private static readonly Dictionary<int, string> FallbackRunes = new()
    {
        [0x00A0] = " ",  // NBSP -> space
        [0x200B] = "",   // zero-width space -> strip
        [0xFEFF] = "",   // BOM -> strip
        [0x2013] = "-",  // en-dash -> hyphen
        [0x2022] = "·",  // bullet -> middle dot
    };

    // Exact copy of re2.exe's OEM->ANSI table at VA 0x00EA0140 (0x3F = keep original byte).
    // Applied at pack time to untouched internal KEY columns in STD.SET so Win1252 script lookups
    // (such as "Treize \xE0 table") stay 100% compatible after dinput8.dll disables runtime 0x8B7AF0.
    private static readonly byte[] Re2OemToAnsiHi =
    [
        0xC7,0xFC,0xE9,0xE2,0xE4,0xE0,0xE5,0xE7,0xEA,0xEB,0xE8,0xEF,0xEE,0xEC,0xC4,0xC5,
        0xC9,0xE6,0xC6,0xF4,0xF6,0xF2,0xFB,0xF9,0xFF,0xD6,0xDC,0xF8,0xA3,0xD8,0xD7,0x83,
        0xE1,0xED,0xF3,0xFA,0xF1,0xD1,0xAA,0xBA,0xBF,0xAE,0xAC,0xBD,0xBC,0xA1,0xAB,0xBB,
        0x3F,0x3F,0x3F,0x3F,0x3F,0xC1,0xC2,0xC0,0xA9,0x3F,0x3F,0x3F,0x3F,0xA2,0xA5,0x3F,
        0x3F,0x3F,0x3F,0x3F,0x3F,0x3F,0xE3,0xC3,0x3F,0x3F,0x3F,0x3F,0x3F,0x3F,0x3F,0xA4,
        0xF0,0xD0,0xCA,0xCB,0xC8,0x27,0xCD,0xCE,0xCF,0x3F,0x3F,0x3F,0x3F,0xA6,0xCC,0x3F,
        0xD3,0xDF,0xD4,0xD2,0xF5,0xD5,0xB5,0xDE,0xFE,0xDA,0xDB,0xD9,0xFD,0xDD,0x3F,0xB4,
        0xB7,0xB1,0x3D,0xBE,0xB6,0xA7,0xF7,0x3F,0xB0,0xA8,0x3F,0xB9,0xB3,0xB2,0x3F,0x3F,
    ];

    static TextEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        GbkStrict = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
        GbkLenient = Encoding.GetEncoding(936);
        Win1252 = Encoding.GetEncoding(1252);
        Cp850 = Encoding.GetEncoding(850);
    }

    public static string DecodeWin1252(ReadOnlySpan<byte> bytes) => Win1252.GetString(bytes);
    public static string DecodeCp850(ReadOnlySpan<byte> bytes) => Cp850.GetString(bytes);
    public static string DecodeGbk(ReadOnlySpan<byte> bytes) => GbkLenient.GetString(bytes);

    public static bool HasNonAsciiBytes(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
            if (b >= 0x80) return true;
        return false;
    }

    public static GbkEncodeResult EncodeGbk(string str, bool allowFallback = true)
    {
        var output = new List<byte>(str.Length * 2);
        var errors = new List<GbkEncodeError>();
        int idx = 0;

        foreach (Rune rune in str.EnumerateRunes())
        {
            int cp = rune.Value;
            if (cp < 0x80)
            {
                output.Add((byte)cp);
                idx++;
                continue;
            }

            string s = rune.ToString();
            try
            {
                byte[] encoded = GbkStrict.GetBytes(s);
                output.AddRange(encoded);
            }
            catch (EncoderFallbackException)
            {
                if (allowFallback && FallbackRunes.TryGetValue(cp, out string? fb))
                {
                    if (fb.Length > 0)
                        output.AddRange(GbkStrict.GetBytes(fb));
                }
                else
                {
                    errors.Add(new GbkEncodeError(idx, s, $"U+{cp:X4}"));
                    output.Add((byte)'?');
                }
            }
            idx++;
        }

        return new GbkEncodeResult(output.ToArray(), errors);
    }

    public static bool ApplyRe2OemToAnsiInPlace(byte[] buf, int start, int len)
    {
        bool changed = false;
        for (int i = start; i < start + len; i++)
        {
            byte b = buf[i];
            if (b >= 0x80)
            {
                byte mapped = Re2OemToAnsiHi[b - 0x80];
                if (mapped != 0x3F && mapped != b)
                {
                    buf[i] = mapped;
                    changed = true;
                }
            }
        }
        return changed;
    }

    public static string FoldLatinToAscii(string str)
    {
        string normalized = str.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;

            switch (c)
            {
                case '’':
                case '‘': sb.Append('\''); break;
                case '“':
                case '”': sb.Append('"'); break;
                case '…': sb.Append("..."); break;
                case '–':
                case '—': sb.Append('-'); break;
                case 'ß': sb.Append("ss"); break;
                case 'Æ': sb.Append("AE"); break;
                case 'æ': sb.Append("ae"); break;
                case 'Œ': sb.Append("OE"); break;
                case 'œ': sb.Append("oe"); break;
                default:
                    sb.Append(c <= 0x7F ? c : ' ');
                    break;
            }
        }
        return sb.ToString();
    }

    public static List<RawLine> SplitRawLines(byte[] buf)
    {
        var lines = new List<RawLine>();
        int start = 0;
        for (int i = 0; i < buf.Length; i++)
        {
            if (buf[i] == (byte)'\n')
            {
                if (i > start && buf[i - 1] == (byte)'\r')
                    lines.Add(new RawLine(buf[start..(i - 1)], buf[(i - 1)..(i + 1)]));
                else
                    lines.Add(new RawLine(buf[start..i], buf[i..(i + 1)]));
                start = i + 1;
            }
        }
        if (start < buf.Length)
            lines.Add(new RawLine(buf[start..], []));
        return lines;
    }

    public static byte[] Concat(IEnumerable<byte[]> chunks)
    {
        int total = 0;
        foreach (byte[] c in chunks) total += c.Length;
        byte[] result = new byte[total];
        int pos = 0;
        foreach (byte[] c in chunks)
        {
            Buffer.BlockCopy(c, 0, result, pos, c.Length);
            pos += c.Length;
        }
        return result;
    }
}
