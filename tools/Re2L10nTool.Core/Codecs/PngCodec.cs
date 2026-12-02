using System.Buffers.Binary;
using System.IO.Compression;

namespace Re2L10nTool.Codecs;

/// <summary>
/// Pure managed, zero-dependency PNG encoder &amp; decoder supporting RGBA/RGB/Palette/Grayscale
/// (8-bit and 16-bit, all 5 PNG scanline filters) for lossless DDS &lt;-&gt; PNG workflows.
/// </summary>
public static class PngCodec
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[n] = c;
        }
        return table;
    }

    private static uint ComputeCrc(ReadOnlySpan<byte> type4, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        for (int i = 0; i < type4.Length; i++)
            c = CrcTable[(c ^ type4[i]) & 0xFF] ^ (c >> 8);
        for (int i = 0; i < data.Length; i++)
            c = CrcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static void WriteChunk(Stream ms, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> hdr = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(hdr[..4], data.Length);
        hdr[4] = (byte)type[0];
        hdr[5] = (byte)type[1];
        hdr[6] = (byte)type[2];
        hdr[7] = (byte)type[3];
        ms.Write(hdr);
        if (data.Length > 0) ms.Write(data);

        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, ComputeCrc(hdr[4..8], data));
        ms.Write(crcBuf);
    }

    public static byte[] EncodeBgra32(int width, int height, byte[] bgra, bool opaqueRgb24 = false)
    {
        if (bgra.Length != width * height * 4)
            throw new ArgumentException($"Expected {width * height * 4} BGRA bytes, got {bgra.Length}.");

        int bpp = opaqueRgb24 ? 3 : 4;
        byte colorType = opaqueRgb24 ? (byte)2 : (byte)6;

        // Build filtered scanlines using PNG Sub filter (type 1)
        int rawRowLen = width * bpp;
        byte[] raw = new byte[height * (1 + rawRowLen)];
        byte[] curRow = new byte[rawRowLen];

        for (int y = 0; y < height; y++)
        {
            int srcOff = y * width * 4;
            if (opaqueRgb24)
            {
                for (int x = 0; x < width; x++)
                {
                    int s = srcOff + x * 4;
                    int d = x * 3;
                    curRow[d]     = bgra[s + 2]; // R
                    curRow[d + 1] = bgra[s + 1]; // G
                    curRow[d + 2] = bgra[s];     // B
                }
            }
            else
            {
                for (int x = 0; x < width; x++)
                {
                    int s = srcOff + x * 4;
                    int d = x * 4;
                    curRow[d]     = bgra[s + 2]; // R
                    curRow[d + 1] = bgra[s + 1]; // G
                    curRow[d + 2] = bgra[s];     // B
                    curRow[d + 3] = bgra[s + 3]; // A
                }
            }

            int dstOff = y * (1 + rawRowLen);
            raw[dstOff] = 1; // Sub filter
            for (int i = 0; i < rawRowLen; i++)
            {
                byte left = i >= bpp ? curRow[i - bpp] : (byte)0;
                raw[dstOff + 1 + i] = unchecked((byte)(curRow[i] - left));
            }
        }

        byte[] idat;
        using (var zms = new MemoryStream())
        {
            using (var zs = new ZLibStream(zms, CompressionLevel.Optimal, leaveOpen: true))
            {
                zs.Write(raw, 0, raw.Length);
            }
            idat = zms.ToArray();
        }

        using var outMs = new MemoryStream(idat.Length + 64);
        outMs.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;          // bit depth
        ihdr[9] = colorType;  // 6=RGBA, 2=RGB
        ihdr[10] = 0;         // deflate
        ihdr[11] = 0;         // filter method
        ihdr[12] = 0;         // non-interlaced
        WriteChunk(outMs, "IHDR", ihdr);
        WriteChunk(outMs, "IDAT", idat);
        WriteChunk(outMs, "IEND", ReadOnlySpan<byte>.Empty);
        return outMs.ToArray();
    }

    public static (int Width, int Height, byte[] Bgra) DecodeToBgra32(byte[] png)
    {
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(PngSignature))
            throw new InvalidDataException("Invalid PNG signature.");

        int width = 0, height = 0;
        byte bitDepth = 0, colorType = 0, interlace = 0;
        byte[]? plte = null;
        byte[]? trns = null;
        using var idatMs = new MemoryStream();

        int pos = 8;
        while (pos + 12 <= png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos, 4));
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            if (len < 0 || pos + 12 + len > png.Length)
                throw new InvalidDataException($"Truncated PNG chunk '{type}'.");

            var payload = png.AsSpan(pos + 8, len);
            switch (type)
            {
                case "IHDR":
                    width     = BinaryPrimitives.ReadInt32BigEndian(payload[0..4]);
                    height    = BinaryPrimitives.ReadInt32BigEndian(payload[4..8]);
                    bitDepth  = payload[8];
                    colorType = payload[9];
                    interlace = payload[12];
                    break;
                case "PLTE":
                    plte = payload.ToArray();
                    break;
                case "tRNS":
                    trns = payload.ToArray();
                    break;
                case "IDAT":
                    idatMs.Write(payload);
                    break;
                case "IEND":
                    pos = png.Length;
                    continue;
            }
            pos += 12 + len;
        }

        if (width <= 0 || height <= 0)
            throw new InvalidDataException("Missing or invalid PNG IHDR.");
        if (interlace != 0)
            throw new NotSupportedException("Interlaced PNGs are not supported; please re-save as non-interlaced PNG.");
        if (bitDepth is not (8 or 16))
            throw new NotSupportedException($"Unsupported PNG bit depth {bitDepth} (expected 8 or 16).");

        int channels = colorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // RGB
            3 => 1, // Indexed
            4 => 2, // Grayscale + Alpha
            6 => 4, // RGBA
            _ => throw new NotSupportedException($"Unsupported PNG color type {colorType}."),
        };

        int bytesPerSample = bitDepth / 8;
        int bpp = channels * bytesPerSample;
        int rowBytes = width * bpp;
        int expectedRaw = height * (1 + rowBytes);

        byte[] raw = new byte[expectedRaw];
        idatMs.Position = 0;
        using (var zs = new ZLibStream(idatMs, CompressionMode.Decompress))
        {
            int totalRead = 0;
            while (totalRead < expectedRaw)
            {
                int r = zs.Read(raw, totalRead, expectedRaw - totalRead);
                if (r <= 0) break;
                totalRead += r;
            }
            if (totalRead < expectedRaw)
                throw new InvalidDataException($"Decompressed PNG data too short: {totalRead} < {expectedRaw}.");
        }

        byte[] prev = new byte[rowBytes];
        byte[] cur = new byte[rowBytes];
        byte[] bgra = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            int srcOff = y * (1 + rowBytes);
            byte filter = raw[srcOff];
            for (int i = 0; i < rowBytes; i++)
            {
                byte x = raw[srcOff + 1 + i];
                byte a = i >= bpp ? cur[i - bpp] : (byte)0;
                byte b = prev[i];
                byte c = i >= bpp ? prev[i - bpp] : (byte)0;

                cur[i] = filter switch
                {
                    0 => x,
                    1 => unchecked((byte)(x + a)),
                    2 => unchecked((byte)(x + b)),
                    3 => unchecked((byte)(x + ((a + b) >> 1))),
                    4 => unchecked((byte)(x + PaethPredictor(a, b, c))),
                    _ => throw new InvalidDataException($"Invalid PNG filter type {filter} at row {y}."),
                };
            }

            int dstRow = y * width * 4;
            switch (colorType)
            {
                case 6: // RGBA
                    for (int x = 0; x < width; x++)
                    {
                        int s = x * bpp;
                        int d = dstRow + x * 4;
                        bgra[d + 2] = cur[s];
                        bgra[d + 1] = cur[s + bytesPerSample];
                        bgra[d]     = cur[s + bytesPerSample * 2];
                        bgra[d + 3] = cur[s + bytesPerSample * 3];
                    }
                    break;
                case 2: // RGB
                    for (int x = 0; x < width; x++)
                    {
                        int s = x * bpp;
                        int d = dstRow + x * 4;
                        byte r = cur[s];
                        byte g = cur[s + bytesPerSample];
                        byte bl = cur[s + bytesPerSample * 2];
                        byte alpha = 255;
                        if (trns is { Length: >= 6 } && bitDepth == 8 &&
                            r == trns[1] && g == trns[3] && bl == trns[5])
                        {
                            alpha = 0;
                        }
                        bgra[d + 2] = r;
                        bgra[d + 1] = g;
                        bgra[d]     = bl;
                        bgra[d + 3] = alpha;
                    }
                    break;
                case 3: // Indexed
                    if (plte is null) throw new InvalidDataException("Indexed PNG missing PLTE chunk.");
                    for (int x = 0; x < width; x++)
                    {
                        int idx = cur[x];
                        int d = dstRow + x * 4;
                        int pOff = idx * 3;
                        bgra[d + 2] = pOff + 2 < plte.Length ? plte[pOff] : (byte)0;
                        bgra[d + 1] = pOff + 2 < plte.Length ? plte[pOff + 1] : (byte)0;
                        bgra[d]     = pOff + 2 < plte.Length ? plte[pOff + 2] : (byte)0;
                        bgra[d + 3] = (trns is not null && idx < trns.Length) ? trns[idx] : (byte)255;
                    }
                    break;
                case 4: // Grayscale + Alpha
                    for (int x = 0; x < width; x++)
                    {
                        int s = x * bpp;
                        int d = dstRow + x * 4;
                        byte g = cur[s];
                        bgra[d] = bgra[d + 1] = bgra[d + 2] = g;
                        bgra[d + 3] = cur[s + bytesPerSample];
                    }
                    break;
                case 0: // Grayscale
                    for (int x = 0; x < width; x++)
                    {
                        int s = x * bpp;
                        int d = dstRow + x * 4;
                        byte g = cur[s];
                        bgra[d] = bgra[d + 1] = bgra[d + 2] = g;
                        bgra[d + 3] = (trns is { Length: >= 2 } && bitDepth == 8 && g == trns[1]) ? (byte)0 : (byte)255;
                    }
                    break;
            }

            (prev, cur) = (cur, prev);
        }

        return (width, height, bgra);
    }

    private static byte PaethPredictor(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return (byte)a;
        return pb <= pc ? (byte)b : (byte)c;
    }
}
