using System.Buffers.Binary;

namespace Re2L10nTool.Codecs;

public sealed class DdsImage
{
    public byte[] Header { get; }
    public int Width { get; }
    public int Height { get; }
    public int BitsPerPixel { get; }
    public byte[] BgraPixels { get; }

    public DdsImage(byte[] header, int width, int height, int bitsPerPixel, byte[] bgraPixels)
    {
        Header = header;
        Width = width;
        Height = height;
        BitsPerPixel = bitsPerPixel;
        BgraPixels = bgraPixels;
    }

    public byte[] CropBgra(int x, int y, int w, int h)
    {
        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > Width || y + h > Height)
            throw new ArgumentOutOfRangeException($"Crop rect ({x},{y},{w}x{h}) out of bounds ({Width}x{Height}).");

        byte[] dst = new byte[w * h * 4];
        int srcStride = Width * 4;
        int dstStride = w * 4;
        for (int row = 0; row < h; row++)
        {
            Buffer.BlockCopy(BgraPixels, (y + row) * srcStride + x * 4, dst, row * dstStride, dstStride);
        }
        return dst;
    }

    public void BlitBgra(int x, int y, int w, int h, byte[] srcBgra)
    {
        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > Width || y + h > Height)
            throw new ArgumentOutOfRangeException($"Blit rect ({x},{y},{w}x{h}) out of bounds ({Width}x{Height}).");
        if (srcBgra.Length != w * h * 4)
            throw new ArgumentException($"Expected {w * h * 4} BGRA bytes, got {srcBgra.Length}.");

        int dstStride = Width * 4;
        int srcStride = w * 4;
        for (int row = 0; row < h; row++)
        {
            Buffer.BlockCopy(srcBgra, row * srcStride, BgraPixels, (y + row) * dstStride + x * 4, srcStride);
        }
    }
}

public sealed record DdsHeaderInfo(
    int Width,
    int Height,
    int MipMapCount,
    int BitsPerPixel,
    bool IsFourCc,
    string FourCc,
    uint RMask,
    uint GMask,
    uint BMask,
    uint AMask)
{
    public bool IsSupportedUncompressedUi =>
        !IsFourCc && MipMapCount <= 1 &&
        ((BitsPerPixel == 32 && RMask == 0x00FF0000 && GMask == 0x0000FF00 && BMask == 0x000000FF && AMask == 0xFF000000) ||
         (BitsPerPixel == 24 && RMask == 0x00FF0000 && GMask == 0x0000FF00 && BMask == 0x000000FF && AMask == 0x00000000));

    public string FormatLabel => IsFourCc ? FourCc : (BitsPerPixel == 32 ? "A8R8G8B8" : BitsPerPixel == 24 ? "R8G8B8" : $"RGB{BitsPerPixel}");
}

/// <summary>
/// Bit-exact lossless codec for Restaurant Empire 2 uncompressed UI DDS textures (32-bit A8R8G8B8 &amp; 24-bit R8G8B8).
/// </summary>
public static class DdsCodec
{
    public const int HeaderSize = 128;

    public static DdsHeaderInfo? InspectHeader(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < HeaderSize) return null;
        if (raw[0] != (byte)'D' || raw[1] != (byte)'D' || raw[2] != (byte)'S' || raw[3] != (byte)' ')
            return null;
        if (BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(4, 4)) != 124)
            return null;

        int height = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(12, 4));
        int width  = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(16, 4));
        int mips   = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(28, 4));
        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(80, 4));
        bool isFourCc = (pfFlags & 0x4u) != 0;
        string fourCc = isFourCc
            ? System.Text.Encoding.ASCII.GetString(raw.Slice(84, 4)).TrimEnd('\0')
            : "";
        int bpp    = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(88, 4));
        uint rMask = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(92, 4));
        uint gMask = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(96, 4));
        uint bMask = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(100, 4));
        uint aMask = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(104, 4));

        return new DdsHeaderInfo(width, height, mips, bpp, isFourCc, fourCc, rMask, gMask, bMask, aMask);
    }

    public static DdsImage Parse(byte[] raw)
    {
        var info = InspectHeader(raw)
            ?? throw new InvalidDataException("Invalid DDS header.");
        if (!info.IsSupportedUncompressedUi)
            throw new NotSupportedException($"Unsupported DDS pixel format: {info.FormatLabel} ({info.Width}x{info.Height}, mips={info.MipMapCount}).");

        int pixelCount = info.Width * info.Height;
        int bytesPerPx = info.BitsPerPixel / 8;
        int expectedLen = HeaderSize + pixelCount * bytesPerPx;
        if (raw.Length < expectedLen)
            throw new InvalidDataException($"DDS data truncated: {raw.Length} < {expectedLen}.");

        byte[] header = new byte[HeaderSize];
        Buffer.BlockCopy(raw, 0, header, 0, HeaderSize);

        byte[] bgra = new byte[pixelCount * 4];
        if (info.BitsPerPixel == 32)
        {
            Buffer.BlockCopy(raw, HeaderSize, bgra, 0, pixelCount * 4);
        }
        else // 24-bit BGR
        {
            int src = HeaderSize;
            int dst = 0;
            for (int i = 0; i < pixelCount; i++)
            {
                bgra[dst]     = raw[src];
                bgra[dst + 1] = raw[src + 1];
                bgra[dst + 2] = raw[src + 2];
                bgra[dst + 3] = 255;
                src += 3;
                dst += 4;
            }
        }

        return new DdsImage(header, info.Width, info.Height, info.BitsPerPixel, bgra);
    }

    public static byte[] Encode(DdsImage img)
    {
        int pixelCount = img.Width * img.Height;
        int bytesPerPx = img.BitsPerPixel / 8;
        byte[] output = new byte[HeaderSize + pixelCount * bytesPerPx];
        Buffer.BlockCopy(img.Header, 0, output, 0, HeaderSize);

        if (img.BitsPerPixel == 32)
        {
            Buffer.BlockCopy(img.BgraPixels, 0, output, HeaderSize, pixelCount * 4);
        }
        else if (img.BitsPerPixel == 24)
        {
            int src = 0;
            int dst = HeaderSize;
            for (int i = 0; i < pixelCount; i++)
            {
                output[dst]     = img.BgraPixels[src];
                output[dst + 1] = img.BgraPixels[src + 1];
                output[dst + 2] = img.BgraPixels[src + 2];
                src += 4;
                dst += 3;
            }
        }
        else
        {
            throw new NotSupportedException($"Unsupported DDS BPP: {img.BitsPerPixel}");
        }

        return output;
    }
}
