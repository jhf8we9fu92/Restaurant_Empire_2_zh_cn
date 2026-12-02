using System.Globalization;
using System.Runtime.InteropServices;

namespace Re2L10nTool.Codecs;

public sealed class DdsRenderStyle
{
    public const string DefaultFont = "SimHei";
    public string Text { get; set; } = "";
    public string Font { get; set; } = DefaultFont;
    public int FontSize { get; set; } = 13;
    public bool Bold { get; set; } = true;
    public string Color { get; set; } = "#FFFFFF";
    public string? OutlineColor { get; set; }
    public int OutlinePx { get; set; }
    public string? ShadowColor { get; set; }
    public int ShadowDx { get; set; }
    public int ShadowDy { get; set; }
    public string Align { get; set; } = "center";   // left | center | right
    public string VAlign { get; set; } = "center";  // top | center | bottom
    public int PadX { get; set; } = 2;
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    public string Background { get; set; } = "transparent"; // transparent | solid:#RRGGBB | edge | original
}

/// <summary>
/// Lightweight Win32 GDI renderer for generating sprite guide overlays (_guide.png)
/// and crisp 2x-supersampled programmatic Chinese UI text sprites (zero NuGet dependencies).
/// </summary>
public static partial class GdiTextRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint hObject);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint hdc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint hdc, uint color);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(
        nint hdc, ref BITMAPINFO pbmi, uint iUsage, out nint ppvBits, nint hSection, uint dwOffset);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateFontW(
        int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet,
        uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily,
        string pszFaceName);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool TextOutW(nint hdc, int x, int y, string lpString, int c);

    private const int TRANSPARENT = 1;
    private const int FW_NORMAL = 400;
    private const int FW_BOLD = 700;
    private const uint DEFAULT_CHARSET = 1;
    private const uint OUT_TT_PRECIS = 4;
    private const uint ANTIALIASED_QUALITY = 4;

    public static (byte R, byte G, byte B, byte A) ParseHexColor(string? hex, byte defaultR = 255, byte defaultG = 255, byte defaultB = 255, byte defaultA = 255)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return (defaultR, defaultG, defaultB, defaultA);

        string s = hex.Trim().TrimStart('#');
        if (s.Length == 6 &&
            byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return (r, g, b, 255);
        }
        if (s.Length == 8 &&
            byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) &&
            byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8) &&
            byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8) &&
            byte.TryParse(s[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
        {
            return (r8, g8, b8, a);
        }
        return (defaultR, defaultG, defaultB, defaultA);
    }

    private static (byte[] AlphaMask, int InkW, int InkH) RasterizeAlphaMask(
        int canvasW, int canvasH, string text, string fontFace, int pxHeight, bool bold,
        string align, string vAlign, int padX, int padY, int offsetX, int offsetY)
    {
        // Rasterize onto a roomy scratch DIB first so tall font leading never clips glyphs,
        // then optically center the actual inked bounding box onto (canvasW, canvasH).
        int scratchW = Math.Max(canvasW + 64, pxHeight * Math.Max(4, text.Length + 2));
        int scratchH = Math.Max(canvasH + 64, pxHeight * 3);

        nint dc = CreateCompatibleDC(0);
        if (dc == 0) throw new InvalidOperationException("CreateCompatibleDC failed.");

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = scratchW,
                biHeight = -scratchH, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            }
        };

        nint dib = CreateDIBSection(dc, ref bmi, 0, out nint bits, 0, 0);
        if (dib == 0 || bits == 0)
        {
            DeleteDC(dc);
            throw new InvalidOperationException("CreateDIBSection failed.");
        }

        nint oldBmp = SelectObject(dc, dib);
        nint hfont = CreateFontW(
            -pxHeight, 0, 0, 0,
            bold ? FW_BOLD : FW_NORMAL,
            0, 0, 0,
            DEFAULT_CHARSET, OUT_TT_PRECIS, 0, ANTIALIASED_QUALITY, 0,
            fontFace);
        nint oldFont = hfont != 0 ? SelectObject(dc, hfont) : 0;

        try
        {
            int totalBytes = scratchW * scratchH * 4;
            byte[] zeros = new byte[totalBytes];
            Marshal.Copy(zeros, 0, bits, totalBytes);

            SetBkMode(dc, TRANSPARENT);
            SetTextColor(dc, 0x00FFFFFFu);
            TextOutW(dc, 16, 16, text, text.Length);
            GdiFlush();

            byte[] raw = new byte[totalBytes];
            Marshal.Copy(bits, raw, 0, totalBytes);

            // Find exact inked bounding box
            int minX = scratchW, minY = scratchH, maxX = -1, maxY = -1;
            for (int y = 0; y < scratchH; y++)
            {
                int rowOff = y * scratchW * 4;
                for (int x = 0; x < scratchW; x++)
                {
                    if (raw[rowOff + x * 4 + 1] > 4)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            byte[] mask = new byte[canvasW * canvasH];
            if (maxX < minX || maxY < minY)
                return (mask, 0, 0);

            int inkW = maxX - minX + 1;
            int inkH = maxY - minY + 1;

            int dstX0 = align.ToLowerInvariant() switch
            {
                "left"  => padX,
                "right" => canvasW - padX - inkW,
                _       => (canvasW - inkW) / 2,
            } + offsetX;

            int dstY0 = vAlign.ToLowerInvariant() switch
            {
                "top"    => padY,
                "bottom" => canvasH - padY - inkH,
                _        => (canvasH - inkH) / 2,
            } + offsetY;

            for (int y = 0; y < inkH; y++)
            {
                int dy = dstY0 + y;
                if (dy < 0 || dy >= canvasH) continue;
                int srcRow = (minY + y) * scratchW * 4;
                int dstRow = dy * canvasW;
                for (int x = 0; x < inkW; x++)
                {
                    int dx = dstX0 + x;
                    if (dx < 0 || dx >= canvasW) continue;
                    mask[dstRow + dx] = raw[srcRow + (minX + x) * 4 + 1];
                }
            }

            return (mask, inkW, inkH);
        }
        finally
        {
            if (oldFont != 0) SelectObject(dc, oldFont);
            if (hfont != 0) DeleteObject(hfont);
            SelectObject(dc, oldBmp);
            DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    /// <summary>
    /// Renders a crisp 2x-supersampled BGRA32 Chinese text sprite matching the configured visual style.
    /// </summary>
    public static byte[] RenderTextSprite(int width, int height, DdsRenderStyle style, byte[]? origBgra = null)
    {
        const int ss = 2;
        int sw = width * ss;
        int sh = height * ss;

        // Auto-fit font size so inked glyphs + outline + shadow never clip horizontally or vertically
        int fontPx = Math.Max(8, style.FontSize) * ss;
        int padX = (style.PadX + style.OutlinePx) * ss;
        int padY = style.OutlinePx * ss;
        int maxTextW = Math.Max(4, sw - padX * 2 - Math.Abs(style.ShadowDx) * ss);
        int maxTextH = Math.Max(4, sh - padY * 2 - Math.Abs(style.ShadowDy) * ss);

        var (fgMask, inkW, inkH) = RasterizeAlphaMask(
            sw, sh, style.Text, style.Font, fontPx, style.Bold,
            style.Align, style.VAlign, padX, padY, style.OffsetX * ss, style.OffsetY * ss);

        if ((inkW > maxTextW || inkH > maxTextH) && fontPx > 14)
        {
            double scaleW = inkW > maxTextW ? (double)maxTextW / inkW : 1.0;
            double scaleH = inkH > maxTextH ? (double)maxTextH / inkH : 1.0;
            int shrunkPx = Math.Max(14, (int)Math.Floor(fontPx * Math.Min(scaleW, scaleH)));
            (fgMask, _, _) = RasterizeAlphaMask(
                sw, sh, style.Text, style.Font, shrunkPx, style.Bold,
                style.Align, style.VAlign, padX, padY, style.OffsetX * ss, style.OffsetY * ss);
        }

        // Prepare supersampled background canvas
        byte[] ssBgra = new byte[sw * sh * 4];
        string bgMode = (style.Background ?? "transparent").Trim();
        if (bgMode.StartsWith("solid:", StringComparison.OrdinalIgnoreCase))
        {
            var (br, bg, bb, ba) = ParseHexColor(bgMode[6..]);
            for (int i = 0; i < sw * sh; i++)
            {
                ssBgra[i * 4]     = bb;
                ssBgra[i * 4 + 1] = bg;
                ssBgra[i * 4 + 2] = br;
                ssBgra[i * 4 + 3] = ba;
            }
        }
        else if (bgMode.Equals("edge", StringComparison.OrdinalIgnoreCase) && origBgra is not null && origBgra.Length == width * height * 4)
        {
            // Sample top-left & bottom-right border average for flat-colored button plates
            var (er, eg, eb, ea) = SampleBorderColor(width, height, origBgra);
            for (int i = 0; i < sw * sh; i++)
            {
                ssBgra[i * 4]     = eb;
                ssBgra[i * 4 + 1] = eg;
                ssBgra[i * 4 + 2] = er;
                ssBgra[i * 4 + 3] = ea;
            }
        }
        else if (bgMode.Equals("original", StringComparison.OrdinalIgnoreCase) && origBgra is not null && origBgra.Length == width * height * 4)
        {
            for (int y = 0; y < sh; y++)
            {
                int oy = y / ss;
                for (int x = 0; x < sw; x++)
                {
                    int ox = x / ss;
                    int s = (oy * width + ox) * 4;
                    int d = (y * sw + x) * 4;
                    ssBgra[d]     = origBgra[s];
                    ssBgra[d + 1] = origBgra[s + 1];
                    ssBgra[d + 2] = origBgra[s + 2];
                    ssBgra[d + 3] = origBgra[s + 3];
                }
            }
        }

        // 1. Drop shadow
        if (!string.IsNullOrWhiteSpace(style.ShadowColor) && (style.ShadowDx != 0 || style.ShadowDy != 0))
        {
            var (sr, sg, sb, sa) = ParseHexColor(style.ShadowColor, 0, 0, 0, 180);
            int dx = style.ShadowDx * ss;
            int dy = style.ShadowDy * ss;
            for (int y = 0; y < sh; y++)
            {
                int sy = y - dy;
                if (sy < 0 || sy >= sh) continue;
                for (int x = 0; x < sw; x++)
                {
                    int sx = x - dx;
                    if (sx < 0 || sx >= sw) continue;
                    int a = fgMask[sy * sw + sx] * sa / 255;
                    if (a > 0) BlendPixel(ssBgra, (y * sw + x) * 4, sr, sg, sb, (byte)a);
                }
            }
        }

        // 2. Outline
        if (style.OutlinePx > 0 && !string.IsNullOrWhiteSpace(style.OutlineColor))
        {
            var (or, og, ob, oa) = ParseHexColor(style.OutlineColor, 0, 0, 0, 255);
            int r = style.OutlinePx * ss;
            int r2 = r * r;
            for (int y = 0; y < sh; y++)
            {
                for (int x = 0; x < sw; x++)
                {
                    byte maxA = 0;
                    for (int dy = -r; dy <= r; dy++)
                    {
                        int sy = y + dy;
                        if (sy < 0 || sy >= sh) continue;
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (dx * dx + dy * dy > r2 + 1) continue;
                            int sx = x + dx;
                            if (sx < 0 || sx >= sw) continue;
                            byte v = fgMask[sy * sw + sx];
                            if (v > maxA) maxA = v;
                        }
                    }
                    int a = maxA * oa / 255;
                    if (a > 0) BlendPixel(ssBgra, (y * sw + x) * 4, or, og, ob, (byte)a);
                }
            }
        }

        // 3. Foreground glyph
        var (fr, fg, fb, fa) = ParseHexColor(style.Color, 255, 255, 255, 255);
        for (int i = 0; i < sw * sh; i++)
        {
            int a = fgMask[i] * fa / 255;
            if (a > 0) BlendPixel(ssBgra, i * 4, fr, fg, fb, (byte)a);
        }

        // 4. Premultiplied 2x2 box downsample to exact (width, height)
        byte[] dst = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int sumA = 0, sumR = 0, sumG = 0, sumB = 0;
                for (int dy = 0; dy < ss; dy++)
                {
                    for (int dx = 0; dx < ss; dx++)
                    {
                        int s = ((y * ss + dy) * sw + (x * ss + dx)) * 4;
                        int a = ssBgra[s + 3];
                        sumA += a;
                        sumB += ssBgra[s] * a;
                        sumG += ssBgra[s + 1] * a;
                        sumR += ssBgra[s + 2] * a;
                    }
                }
                int d = (y * width + x) * 4;
                int outA = (sumA + 2) / 4;
                if (outA > 0 && sumA > 0)
                {
                    dst[d]     = (byte)Math.Clamp((sumB + sumA / 2) / sumA, 0, 255);
                    dst[d + 1] = (byte)Math.Clamp((sumG + sumA / 2) / sumA, 0, 255);
                    dst[d + 2] = (byte)Math.Clamp((sumR + sumA / 2) / sumA, 0, 255);
                    dst[d + 3] = (byte)Math.Clamp(outA, 0, 255);
                }
            }
        }
        return dst;
    }

    /// <summary>
    /// Generates a visual guide image (_guide.png) overlaying crisp bounding boxes and sprite names on an atlas.
    /// </summary>
    public static byte[] RenderGuideOverlay(int width, int height, byte[] atlasBgra, IReadOnlyList<BmpSprite> sprites)
    {
        // Composite onto a subtle checkerboard so white transparent text is clearly visible
        byte[] outBgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool dark = (((x >> 3) + (y >> 3)) & 1) == 0;
                byte bg = dark ? (byte)36 : (byte)52;
                int i = (y * width + x) * 4;
                outBgra[i] = bg;
                outBgra[i + 1] = bg;
                outBgra[i + 2] = bg;
                outBgra[i + 3] = 255;
                BlendPixel(outBgra, i, atlasBgra[i + 2], atlasBgra[i + 1], atlasBgra[i], atlasBgra[i + 3]);
            }
        }

        (byte R, byte G, byte B)[] palette =
        [
            (255, 70, 70),
            (60, 220, 255),
            (255, 220, 50),
            (100, 255, 120),
            (255, 130, 230),
        ];

        for (int idx = 0; idx < sprites.Count; idx++)
        {
            var sp = sprites[idx];
            if (sp.Width <= 0 || sp.Height <= 0) continue;
            var (cr, cg, cb) = palette[idx % palette.Length];

            int x1 = Math.Clamp(sp.X1, 0, width - 1);
            int y1 = Math.Clamp(sp.Y1, 0, height - 1);
            int x2 = Math.Clamp(sp.X1 + sp.Width - 1, 0, width - 1);
            int y2 = Math.Clamp(sp.Y1 + sp.Height - 1, 0, height - 1);

            // Draw 1px bounding rectangle
            for (int x = x1; x <= x2; x++)
            {
                SetOpaque(outBgra, (y1 * width + x) * 4, cr, cg, cb);
                SetOpaque(outBgra, (y2 * width + x) * 4, cr, cg, cb);
            }
            for (int y = y1; y <= y2; y++)
            {
                SetOpaque(outBgra, (y * width + x1) * 4, cr, cg, cb);
                SetOpaque(outBgra, (y * width + x2) * 4, cr, cg, cb);
            }

            // Draw compact sprite name badge when large enough
            if (sp.Width >= 24 && sp.Height >= 11)
            {
                int lblW = Math.Min(sp.Width, Math.Max(36, sp.Name.Length * 7 + 6));
                int lblH = Math.Min(sp.Height, 12);
                var (mask, _, _) = RasterizeAlphaMask(lblW, lblH, sp.Name, "Consolas", 10, bold: false, "left", "center", 2, 0, 0, 0);
                for (int ly = 0; ly < lblH && y1 + ly < height; ly++)
                {
                    for (int lx = 0; lx < lblW && x1 + lx < width; lx++)
                    {
                        int dst = ((y1 + ly) * width + (x1 + lx)) * 4;
                        BlendPixel(outBgra, dst, 0, 0, 0, 165);
                        byte a = mask[ly * lblW + lx];
                        if (a > 0) BlendPixel(outBgra, dst, cr, cg, cb, a);
                    }
                }
            }
        }

        return outBgra;
    }

    private static (byte R, byte G, byte B, byte A) SampleBorderColor(int w, int h, byte[] bgra)
    {
        long sr = 0, sg = 0, sb = 0, sa = 0, cnt = 0;
        void Add(int x, int y)
        {
            int i = (y * w + x) * 4;
            sb += bgra[i];
            sg += bgra[i + 1];
            sr += bgra[i + 2];
            sa += bgra[i + 3];
            cnt++;
        }
        for (int x = 0; x < w; x++) { Add(x, 0); if (h > 1) Add(x, h - 1); }
        for (int y = 1; y < h - 1; y++) { Add(0, y); if (w > 1) Add(w - 1, y); }
        if (cnt == 0) return (0, 0, 0, 0);
        return ((byte)(sr / cnt), (byte)(sg / cnt), (byte)(sb / cnt), (byte)(sa / cnt));
    }

    private static void SetOpaque(byte[] bgra, int off, byte r, byte g, byte b)
    {
        bgra[off] = b;
        bgra[off + 1] = g;
        bgra[off + 2] = r;
        bgra[off + 3] = 255;
    }

    private static void BlendPixel(byte[] dst, int off, byte sr, byte sg, byte sb, byte sa)
    {
        if (sa == 0) return;
        if (sa == 255)
        {
            dst[off] = sb;
            dst[off + 1] = sg;
            dst[off + 2] = sr;
            dst[off + 3] = 255;
            return;
        }
        int da = dst[off + 3];
        int invSa = 255 - sa;
        int outA = sa + (da * invSa + 127) / 255;
        if (outA == 0) return;
        dst[off]     = (byte)Math.Clamp((sb * sa + dst[off]     * da * invSa / 255 + outA / 2) / outA, 0, 255);
        dst[off + 1] = (byte)Math.Clamp((sg * sa + dst[off + 1] * da * invSa / 255 + outA / 2) / outA, 0, 255);
        dst[off + 2] = (byte)Math.Clamp((sr * sa + dst[off + 2] * da * invSa / 255 + outA / 2) / outA, 0, 255);
        dst[off + 3] = (byte)Math.Clamp(outA, 0, 255);
    }
}
