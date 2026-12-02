using System.Buffers.Binary;
using System.Text;

namespace Re2L10nTool.Codecs;

public sealed record BmpSprite(
    string Name,
    string DdsStem,
    int X1,
    int Y1,
    int X2,
    int Y2,
    int Width,
    int Height)
{
    public string SafeFileName => BmpBinCodec.ToSafeFileName(Name);
}

public sealed record BmpBinAtlas(string BinFileName, string DdsStem, List<BmpSprite> Sprites);

/// <summary>
/// Parser for resource/BMP_*.BIN sprite-atlas coordinate tables (9-byte header + N x 56-byte sprite records).
/// </summary>
public static class BmpBinCodec
{
    public const int HeaderSize = 9;
    public const int RecordSize = 56;

    public static List<BmpSprite> Parse(byte[] buf)
    {
        if (buf.Length < HeaderSize)
            throw new InvalidDataException($"BMP_*.BIN too short ({buf.Length} bytes).");

        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(1, 4));
        int expected = HeaderSize + count * RecordSize;
        if (buf.Length < expected)
            throw new InvalidDataException($"BMP_*.BIN truncated: {buf.Length} < {expected} (count={count}).");

        var list = new List<BmpSprite>(count);
        for (int i = 0; i < count; i++)
        {
            int off = HeaderSize + i * RecordSize;
            string name = ReadAsciiZ(buf, off, 9);
            string dds  = ReadAsciiZ(buf, off + 9, 33);
            int x1 = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(off + 42, 2));
            int y1 = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(off + 44, 2));
            int x2 = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(off + 46, 2));
            int y2 = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(off + 48, 2));
            int w  = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(off + 52, 2));
            int h  = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(off + 54, 2));

            list.Add(new BmpSprite(name, dds, x1, y1, x2, y2, w, h));
        }

        return list;
    }

    /// <summary>
    /// Scans all resource/BMP_*.BIN files and maps lower-case DDS stem -> sprite atlas.
    /// </summary>
    public static Dictionary<string, BmpBinAtlas> LoadAllAtlases(string gameDir)
    {
        var map = new Dictionary<string, BmpBinAtlas>(StringComparer.OrdinalIgnoreCase);
        string resDir = Path.Combine(gameDir, "resource");
        if (!Directory.Exists(resDir)) return map;

        foreach (string path in Directory.GetFiles(resDir, "BMP_*.BIN").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string binName = Path.GetFileName(path);
            byte[] buf = File.ReadAllBytes(path);
            var sprites = Parse(buf);
            if (sprites.Count == 0) continue;

            foreach (var grp in sprites.GroupBy(s => s.DdsStem, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(grp.Key)) continue;
                map[grp.Key] = new BmpBinAtlas(binName, grp.Key, grp.ToList());
            }
        }

        return map;
    }

    public static string ToSafeFileName(string spriteName)
    {
        var sb = new StringBuilder(spriteName.Length + 4);
        foreach (char ch in spriteName)
        {
            if (ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*')
                sb.Append($"_x{(int)ch:X2}_");
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string ReadAsciiZ(byte[] buf, int offset, int maxLen)
    {
        int nul = Array.IndexOf(buf, (byte)0, offset, maxLen);
        int len = nul >= 0 ? nul - offset : maxLen;
        return Encoding.ASCII.GetString(buf, offset, len);
    }
}
