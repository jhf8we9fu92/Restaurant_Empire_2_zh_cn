using System.Buffers.Binary;
using System.Text;

namespace Re2L10nTool.Codecs;

public sealed record ResArchiveEntry(string Name, byte[] RawName, byte[] Data);

/// <summary>
/// Bit-exact parser &amp; packer for Enlight 38-byte index .res archives
/// (campaign1.res, campaign2.res, scenario.res, ccscript.res, sscript.res, etc.).
/// Layout: uint32 count, count * (char[34] + uint32 offset), 1 sentinel (34 NULs + uint32 totalSize), payloads.
/// </summary>
public static class ResArchiveCodec
{
    private const int EntryStride = 38;
    private const int NameLen = 34;

    public static List<ResArchiveEntry> Parse(byte[] buf)
    {
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(0, 4));
        int headerSize = 4 + (int)(count + 1) * EntryStride;
        if (buf.Length < headerSize)
            throw new InvalidDataException($"Invalid .res archive: size {buf.Length} < header {headerSize}");

        var entries = new List<ResArchiveEntry>((int)count);
        for (int i = 0; i < (int)count; i++)
        {
            int recOff = 4 + i * EntryStride;
            byte[] rawName = buf[recOff..(recOff + NameLen)];
            int nul = Array.IndexOf(rawName, (byte)0);
            if (nul < 0) nul = NameLen;
            string name = Encoding.ASCII.GetString(rawName, 0, nul);

            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(recOff + NameLen, 4));
            uint nextOffset = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(recOff + EntryStride + NameLen, 4));
            if (offset < (uint)headerSize || nextOffset < offset || nextOffset > (uint)buf.Length)
                throw new InvalidDataException($"Invalid .res entry {i} ({name}): offset={offset}, next={nextOffset}");

            entries.Add(new ResArchiveEntry(name, rawName, buf[(int)offset..(int)nextOffset]));
        }
        return entries;
    }

    public static byte[] Pack(IReadOnlyList<ResArchiveEntry> entries)
    {
        int count = entries.Count;
        int headerSize = 4 + (count + 1) * EntryStride;
        int totalData = entries.Sum(e => e.Data.Length);
        byte[] output = new byte[headerSize + totalData];

        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(0, 4), (uint)count);
        int dataPos = headerSize;
        for (int i = 0; i < count; i++)
        {
            var e = entries[i];
            int recOff = 4 + i * EntryStride;
            if (e.RawName.Length == NameLen)
            {
                Buffer.BlockCopy(e.RawName, 0, output, recOff, NameLen);
            }
            else
            {
                byte[] nb = Encoding.ASCII.GetBytes(e.Name);
                if (nb.Length >= NameLen)
                    throw new InvalidOperationException($"Archive entry name too long: {e.Name}");
                Buffer.BlockCopy(nb, 0, output, recOff, nb.Length);
            }
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(recOff + NameLen, 4), (uint)dataPos);
            Buffer.BlockCopy(e.Data, 0, output, dataPos, e.Data.Length);
            dataPos += e.Data.Length;
        }

        // Write sentinel entry with total file length
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4 + count * EntryStride + NameLen, 4), (uint)dataPos);
        return output;
    }
}
