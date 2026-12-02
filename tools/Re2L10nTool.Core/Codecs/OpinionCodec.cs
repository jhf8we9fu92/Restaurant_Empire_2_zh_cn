using System.Buffers.Binary;
using System.Text;

namespace Re2L10nTool.Codecs;

public sealed record OpinionEntry(string Id, int Group, int Index, int Level, int EntryOffset, string En, bool IsIgnore);

/// <summary>
/// Bit-exact parser &amp; repacker for resource/opinion.res (re2.exe OpinionRes::read_file @ 0x72E780).
/// </summary>
public static class OpinionCodec
{
    public const int MaxBytes = 150;

    public static List<OpinionEntry> Parse(byte[] buf)
    {
        int pos = 0;
        short groupCount = BinaryPrimitives.ReadInt16LittleEndian(buf.AsSpan(pos, 2));
        pos += 2;

        var result = new List<OpinionEntry>();
        for (int g = 0; g < groupCount; g++)
        {
            sbyte entryCount = (sbyte)buf[pos + 8];
            pos += 9;

            for (int e = 0; e < entryCount; e++)
            {
                int entryOffset = pos;
                byte level = buf[pos];
                uint condPtr = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(pos + 0x98, 4));
                sbyte condCount = (sbyte)buf[pos + 0x9C];
                pos += 0x9D;
                if (condPtr != 0)
                    pos += condCount * 5;

                int nul = 1;
                while (nul < 0x98 && buf[entryOffset + nul] != 0) nul++;
                string en = TextEncoding.Latin1.GetString(buf, entryOffset + 1, nul - 1);
                bool isIgnore = en == "IGNORE";

                if (!isIgnore)
                    result.Add(new OpinionEntry($"g{g}_e{e}", g, e, level, entryOffset, en, false));
            }
        }

        if (pos != buf.Length)
            throw new InvalidDataException($"opinion.res parse mismatch: consumed {pos} of {buf.Length} bytes.");

        return result;
    }

    public static (byte[] Buffer, List<string> Errors) Repack(
        byte[] origBuf,
        IReadOnlyDictionary<string, string> translationsById)
    {
        var entries = Parse(origBuf);
        byte[] output = (byte[])origBuf.Clone();
        var errors = new List<string>();

        foreach (var item in entries)
        {
            if (!translationsById.TryGetValue(item.Id, out string? zh) || string.IsNullOrEmpty(zh))
                continue;

            var enc = TextEncoding.EncodeGbk(zh);
            if (enc.Errors.Count > 0)
            {
                errors.Add($"{item.Id}: non-GBK characters");
                continue;
            }
            if (enc.Bytes.Length > MaxBytes)
            {
                errors.Add($"{item.Id}: GBK length {enc.Bytes.Length} > {MaxBytes}");
                continue;
            }

            Array.Clear(output, item.EntryOffset + 1, 0x97);
            Buffer.BlockCopy(enc.Bytes, 0, output, item.EntryOffset + 1, enc.Bytes.Length);
        }

        return (output, errors);
    }
}
