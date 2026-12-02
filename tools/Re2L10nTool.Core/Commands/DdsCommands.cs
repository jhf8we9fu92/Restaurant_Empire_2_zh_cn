using System.Text.RegularExpressions;
using Re2L10nTool.Codecs;
using Re2L10nTool.Models;

namespace Re2L10nTool.Commands;

public static partial class DdsCommands
{
    [GeneratedRegex(@"奇迹餐厅|餐厅帝国")]
    private static partial Regex ForbiddenBrandRegex();

    private static HashSet<string>? ParseFilter(string? filterCsv)
    {
        if (string.IsNullOrWhiteSpace(filterCsv)) return null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in filterCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            set.Add(part);
            set.Add(Path.GetFileNameWithoutExtension(part));
        }
        return set.Count > 0 ? set : null;
    }

    private static Dictionary<string, string> IndexGameDdsFiles(string gameDir)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string ddsDir = Path.Combine(gameDir, "int6x4");
        if (!Directory.Exists(ddsDir)) return map;

        foreach (string path in Directory.GetFiles(ddsDir, "*.dds").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(path);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            map[stem] = fileName;
        }
        return map;
    }

    /// <summary>
    /// Extracts uncompressed UI DDS textures into tools/dds_work/ as PNGs + sprite slices + _guide.png overlays.
    /// </summary>
    public static int RunExtract(RepoPaths paths, string gameDir, string? filterCsv = null, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        string ddsDir = Path.Combine(gameDir, "int6x4");
        if (!Directory.Exists(ddsDir))
        {
            log.Error($"[DDS Extract] int6x4 directory not found: {ddsDir}");
            return 1;
        }

        var filter = ParseFilter(filterCsv);
        var bmpAtlases = BmpBinCodec.LoadAllAtlases(gameDir);
        var ddsFiles = IndexGameDdsFiles(gameDir);

        Directory.CreateDirectory(paths.DdsWorkDir);
        var catalog = new DdsCatalogJson();
        int extracted = 0, skipped = 0, totalSprites = 0;

        foreach (var (stem, fileName) in ddsFiles.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
        {
            byte[] raw = RepoPaths.ReadStockFile(gameDir, $"int6x4/{fileName}");
            var hdr = DdsCodec.InspectHeader(raw);
            if (hdr is null || !hdr.IsSupportedUncompressedUi)
            {
                skipped++;
                continue;
            }

            bmpAtlases.TryGetValue(stem, out var bmpAtlas);
            catalog.Atlases.Add(new DdsCatalogEntryJson
            {
                DdsFile = fileName,
                Stem = stem,
                Width = hdr.Width,
                Height = hdr.Height,
                Format = hdr.FormatLabel,
                BmpBin = bmpAtlas?.BinFileName,
                SpriteCount = bmpAtlas?.Sprites.Count ?? 0,
            });

            if (filter is not null && !filter.Contains(stem) && !filter.Contains(fileName))
                continue;

            var img = DdsCodec.Parse(raw);
            string outDir = Path.Combine(paths.DdsWorkDir, stem);
            Directory.CreateDirectory(outDir);

            // 1. Full atlas PNG
            bool opaque24 = img.BitsPerPixel == 24;
            File.WriteAllBytes(Path.Combine(outDir, "atlas.png"),
                PngCodec.EncodeBgra32(img.Width, img.Height, img.BgraPixels, opaqueRgb24: opaque24));

            // 2. Sprites + guide overlay if BMP_*.BIN exists
            if (bmpAtlas is not null && bmpAtlas.Sprites.Count > 0)
            {
                string spDir = Path.Combine(outDir, "sprites");
                Directory.CreateDirectory(spDir);

                var meta = new DdsSpritesMetaJson
                {
                    DdsFile = fileName,
                    Width = img.Width,
                    Height = img.Height,
                    Format = hdr.FormatLabel,
                    BmpBin = bmpAtlas.BinFileName,
                };

                foreach (var sp in bmpAtlas.Sprites)
                {
                    if (sp.Width <= 0 || sp.Height <= 0 ||
                        sp.X1 < 0 || sp.Y1 < 0 ||
                        sp.X1 + sp.Width > img.Width || sp.Y1 + sp.Height > img.Height)
                    {
                        continue;
                    }

                    string pngName = $"{sp.SafeFileName}.png";
                    byte[] crop = img.CropBgra(sp.X1, sp.Y1, sp.Width, sp.Height);
                    File.WriteAllBytes(Path.Combine(spDir, pngName),
                        PngCodec.EncodeBgra32(sp.Width, sp.Height, crop, opaqueRgb24: opaque24));

                    meta.Sprites.Add(new DdsSpriteRectJson
                    {
                        Name = sp.Name,
                        File = pngName,
                        X = sp.X1,
                        Y = sp.Y1,
                        Width = sp.Width,
                        Height = sp.Height,
                    });
                    totalSprites++;
                }

                L10nJson.Write(Path.Combine(outDir, "sprites.json"), meta);

                byte[] guideBgra = GdiTextRenderer.RenderGuideOverlay(img.Width, img.Height, img.BgraPixels, bmpAtlas.Sprites);
                File.WriteAllBytes(Path.Combine(outDir, "_guide.png"),
                    PngCodec.EncodeBgra32(img.Width, img.Height, guideBgra, opaqueRgb24: true));

                log.Info($"  [DDS] {fileName,-22} {img.Width}x{img.Height} {hdr.FormatLabel,-8} -> atlas.png + _guide.png + {meta.Sprites.Count} sprites");
            }
            else
            {
                log.Info($"  [DDS] {fileName,-22} {img.Width}x{img.Height} {hdr.FormatLabel,-8} -> atlas.png (standalone)");
            }

            extracted++;
        }

        L10nJson.Write(Path.Combine(paths.DdsWorkDir, "catalog.json"), catalog);
        log.Info($"\n[DDS Extract] Done! Extracted {extracted} UI atlas(es) ({totalSprites} sprites) to: {paths.DdsWorkDir}");
        log.Info($"[DDS Extract] Catalog written ({catalog.Atlases.Count} supported UI DDS; skipped {skipped} font/DXT files).");
        return 0;
    }

    /// <summary>
    /// Renders all programmatic ("mode": "render") sprite PNGs declared in l10n/dds/dds_manifest.json.
    /// Never overwrites "mode": "manual" sprites.
    /// </summary>
    public static int RunRender(RepoPaths paths, string gameDir, string? filterCsv = null, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        string manifestPath = Path.Combine(paths.DdsL10nDir, "dds_manifest.json");
        var manifest = L10nJson.Read<DdsManifestJson>(manifestPath);
        if (manifest is null || manifest.Atlases.Count == 0)
        {
            log.Error($"[DDS Render] Manifest not found or empty: {manifestPath}");
            return 1;
        }

        var filter = ParseFilter(filterCsv);
        var bmpAtlases = BmpBinCodec.LoadAllAtlases(gameDir);
        var ddsFiles = IndexGameDdsFiles(gameDir);

        int rendered = 0, manualSkipped = 0, errors = 0;

        foreach (var atlas in manifest.Atlases)
        {
            string stem = Path.GetFileNameWithoutExtension(atlas.Dds);
            if (filter is not null && !filter.Contains(stem) && !filter.Contains(atlas.Dds))
                continue;

            if (!ddsFiles.TryGetValue(stem, out string? exactDds))
            {
                log.Error($"[DDS Render] DDS file not found in game int6x4/: {atlas.Dds}");
                errors++;
                continue;
            }
            if (!bmpAtlases.TryGetValue(stem, out var bmpAtlas))
            {
                log.Error($"[DDS Render] No BMP_*.BIN sprite table found for: {atlas.Dds}");
                errors++;
                continue;
            }

            var spriteMap = bmpAtlas.Sprites.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
            byte[] raw = RepoPaths.ReadStockFile(gameDir, $"int6x4/{exactDds}");
            var img = DdsCodec.Parse(raw);
            bool opaque24 = img.BitsPerPixel == 24;

            string spOutDir = Path.Combine(paths.DdsL10nDir, stem, "sprites");
            Directory.CreateDirectory(spOutDir);

            foreach (var spSpec in atlas.Sprites)
            {
                if (!spSpec.Mode.Equals("render", StringComparison.OrdinalIgnoreCase))
                {
                    manualSkipped++;
                    continue;
                }
                if (string.IsNullOrEmpty(spSpec.Text))
                {
                    log.Error($"[DDS Render] {atlas.Dds}/{spSpec.Name}: mode='render' requires non-empty 'text'.");
                    errors++;
                    continue;
                }
                if (ForbiddenBrandRegex().IsMatch(spSpec.Text))
                {
                    log.Error($"[DDS Render] {atlas.Dds}/{spSpec.Name}: forbidden translation of 'Restaurant Empire' in \"{spSpec.Text}\".");
                    errors++;
                    continue;
                }
                if (!spriteMap.TryGetValue(spSpec.Name, out var sp))
                {
                    log.Error($"[DDS Render] {atlas.Dds}: sprite '{spSpec.Name}' not found in {bmpAtlas.BinFileName}.");
                    errors++;
                    continue;
                }

                byte[] origCrop = img.CropBgra(sp.X1, sp.Y1, sp.Width, sp.Height);
                var style = new DdsRenderStyle
                {
                    Text = spSpec.Text,
                    Font = spSpec.Font ?? DdsRenderStyle.DefaultFont,
                    FontSize = spSpec.FontSize ?? Math.Max(10, sp.Height - 2),
                    Bold = spSpec.Bold ?? true,
                    Color = spSpec.Color ?? "#FFFFFF",
                    OutlineColor = spSpec.OutlineColor,
                    OutlinePx = spSpec.OutlinePx ?? 0,
                    ShadowColor = spSpec.ShadowColor,
                    ShadowDx = spSpec.ShadowDx ?? 0,
                    ShadowDy = spSpec.ShadowDy ?? 0,
                    Align = spSpec.Align ?? "center",
                    VAlign = spSpec.VAlign ?? "center",
                    PadX = spSpec.PadX ?? 2,
                    OffsetX = spSpec.OffsetX ?? 0,
                    OffsetY = spSpec.OffsetY ?? 0,
                    Background = spSpec.Background ?? "transparent",
                };

                byte[] renderedBgra = GdiTextRenderer.RenderTextSprite(sp.Width, sp.Height, style, origCrop);
                string dstPath = Path.Combine(spOutDir, $"{sp.SafeFileName}.png");
                File.WriteAllBytes(dstPath, PngCodec.EncodeBgra32(sp.Width, sp.Height, renderedBgra, opaqueRgb24: opaque24));
                rendered++;
                log.Info($"  [Render] {stem}/sprites/{sp.SafeFileName}.png ({sp.Width}x{sp.Height}) <- \"{spSpec.Text}\"");
            }
        }

        if (errors > 0)
        {
            log.Error($"\n[DDS Render] Failed with {errors} error(s).");
            return 1;
        }

        log.Info($"\n[DDS Render] Done! Rendered {rendered} sprite PNG(s) (preserved {manualSkipped} manual sprite(s)).");
        return 0;
    }

    public static void ValidateDds(
        RepoPaths paths,
        string? gameDir,
        List<(string File, string Loc, string Message)> issues,
        out int atlasCount,
        out int overrideCount)
    {
        atlasCount = 0;
        overrideCount = 0;
        if (!Directory.Exists(paths.DdsL10nDir)) return;

        bool hasGame = !string.IsNullOrEmpty(gameDir) && Directory.Exists(Path.Combine(gameDir, "int6x4"));
        var bmpAtlases = hasGame ? BmpBinCodec.LoadAllAtlases(gameDir!) : new Dictionary<string, BmpBinAtlas>(StringComparer.OrdinalIgnoreCase);
        var ddsFiles = hasGame ? IndexGameDdsFiles(gameDir!) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Validate manifest rules
        string manifestPath = Path.Combine(paths.DdsL10nDir, "dds_manifest.json");
        var manifest = L10nJson.Read<DdsManifestJson>(manifestPath);
        if (manifest is not null)
        {
            foreach (var atlas in manifest.Atlases)
            {
                string stem = Path.GetFileNameWithoutExtension(atlas.Dds);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var sp in atlas.Sprites)
                {
                    if (!seen.Add(sp.Name))
                        issues.Add(("dds/dds_manifest.json", $"{atlas.Dds}/{sp.Name}", "Duplicate sprite entry in manifest"));
                    if (!string.IsNullOrEmpty(sp.Text) && ForbiddenBrandRegex().IsMatch(sp.Text))
                        issues.Add(("dds/dds_manifest.json", $"{atlas.Dds}/{sp.Name}", $"Forbidden translation of 'Restaurant Empire': \"{sp.Text}\""));

                    string expectedPng = Path.Combine(paths.DdsL10nDir, stem, "sprites", $"{BmpBinCodec.ToSafeFileName(sp.Name)}.png");
                    if (!File.Exists(expectedPng))
                        issues.Add(("dds/dds_manifest.json", $"{atlas.Dds}/{sp.Name}", $"Missing sprite PNG (run dds-render or add manual PNG): {expectedPng}"));
                }
            }
        }

        // 2. Validate every override PNG under l10n/dds/<stem>/
        foreach (string dir in Directory.GetDirectories(paths.DdsL10nDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileName(dir);
            string fullPng = Path.Combine(dir, "full.png");
            string spDir = Path.Combine(dir, "sprites");
            string[] spPngs = Directory.Exists(spDir)
                ? Directory.GetFiles(spDir, "*.png").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()
                : [];

            bool hasFull = File.Exists(fullPng);
            if (!hasFull && spPngs.Length == 0) continue;

            atlasCount++;

            DdsHeaderInfo? ddsHdr = null;
            if (hasGame)
            {
                if (!ddsFiles.TryGetValue(stem, out string? exactDds))
                {
                    issues.Add(($"dds/{stem}", "atlas", $"No matching int6x4/{stem}.dds found in game directory"));
                }
                else
                {
                    byte[] raw = RepoPaths.ReadStockFile(gameDir!, $"int6x4/{exactDds}");
                    ddsHdr = DdsCodec.InspectHeader(raw);
                    if (ddsHdr is null || !ddsHdr.IsSupportedUncompressedUi)
                        issues.Add(($"dds/{stem}", exactDds, $"Unsupported DDS format: {ddsHdr?.FormatLabel ?? "invalid"}"));
                }
            }

            if (hasFull)
            {
                overrideCount++;
                try
                {
                    var (pw, ph, _) = PngCodec.DecodeToBgra32(File.ReadAllBytes(fullPng));
                    if (ddsHdr is not null && (pw != ddsHdr.Width || ph != ddsHdr.Height))
                        issues.Add(($"dds/{stem}/full.png", "size", $"PNG size {pw}x{ph} != DDS size {ddsHdr.Width}x{ddsHdr.Height}"));
                }
                catch (Exception ex)
                {
                    issues.Add(($"dds/{stem}/full.png", "decode", ex.Message));
                }
            }

            if (spPngs.Length > 0)
            {
                Dictionary<string, BmpSprite>? bySafeName = null;
                if (hasGame)
                {
                    if (!bmpAtlases.TryGetValue(stem, out var bmpAtlas))
                    {
                        issues.Add(($"dds/{stem}", "sprites", $"No resource/BMP_*.BIN sprite map found for '{stem}'"));
                    }
                    else
                    {
                        bySafeName = bmpAtlas.Sprites.ToDictionary(s => s.SafeFileName, StringComparer.OrdinalIgnoreCase);
                    }
                }

                foreach (string pngPath in spPngs)
                {
                    overrideCount++;
                    string safeName = Path.GetFileNameWithoutExtension(pngPath);
                    try
                    {
                        var (pw, ph, _) = PngCodec.DecodeToBgra32(File.ReadAllBytes(pngPath));
                        if (bySafeName is not null)
                        {
                            if (!bySafeName.TryGetValue(safeName, out var sp))
                            {
                                issues.Add(($"dds/{stem}/sprites/{safeName}.png", safeName, $"Sprite '{safeName}' not found in BMP_*.BIN"));
                            }
                            else
                            {
                                if (pw != sp.Width || ph != sp.Height)
                                    issues.Add(($"dds/{stem}/sprites/{safeName}.png", sp.Name, $"PNG size {pw}x{ph} != sprite size {sp.Width}x{sp.Height}"));
                                if (ddsHdr is not null && (sp.X1 + sp.Width > ddsHdr.Width || sp.Y1 + sp.Height > ddsHdr.Height))
                                    issues.Add(($"dds/{stem}/sprites/{safeName}.png", sp.Name, $"Sprite rect exceeds DDS bounds {ddsHdr.Width}x{ddsHdr.Height}"));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        issues.Add(($"dds/{stem}/sprites/{safeName}.png", safeName, ex.Message));
                    }
                }
            }
        }
    }

    public static int RunValidate(RepoPaths paths, string? gameDir = null, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        var issues = new List<(string File, string Loc, string Message)>();
        ValidateDds(paths, gameDir, issues, out int atlases, out int overrides);

        log.Info($"=== DDS Localization Summary ===");
        log.Info($"  DDS UI贴图覆盖: {atlases} 个图集, {overrides} 张覆盖 PNG");
        if (issues.Count > 0)
        {
            log.Error($"\n[DDS Validate] FAILED with {issues.Count} issue(s):");
            foreach (var (f, loc, msg) in issues.Take(40))
                log.Error($"  - [{f}] {loc}: {msg}");
            return 1;
        }
        log.Info("\n[DDS Validate] PASS: 0 errors.");
        return 0;
    }

    /// <summary>
    /// Packs all l10n/dds/ overrides into tools/dist/int6x4/*.dds and appends entries to produced list.
    /// Returns error count (0 = success).
    /// </summary>
    public static int PackDdsIntoDist(
        RepoPaths paths,
        string gameDir,
        bool onlyChanged,
        List<(string RelPath, bool Changed)> produced,
        IToolLogger log)
    {
        if (!Directory.Exists(paths.DdsL10nDir)) return 0;

        var bmpAtlases = BmpBinCodec.LoadAllAtlases(gameDir);
        var ddsFiles = IndexGameDdsFiles(gameDir);
        int packedAtlases = 0, totalSpritesPatched = 0, errorCount = 0;

        foreach (string dir in Directory.GetDirectories(paths.DdsL10nDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileName(dir);
            string fullPng = Path.Combine(dir, "full.png");
            string spDir = Path.Combine(dir, "sprites");
            string[] spPngs = Directory.Exists(spDir)
                ? Directory.GetFiles(spDir, "*.png").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()
                : [];

            bool hasFull = File.Exists(fullPng);
            if (!hasFull && spPngs.Length == 0) continue;

            if (!ddsFiles.TryGetValue(stem, out string? exactDds))
            {
                log.Error($"[DDS Pack] ERROR: int6x4/{stem}.dds not found in game directory.");
                errorCount++;
                continue;
            }

            string relPath = $"int6x4/{exactDds}";
            byte[] origBuf = RepoPaths.ReadStockFile(gameDir, relPath);
            var img = DdsCodec.Parse(origBuf);

            if (hasFull)
            {
                var (pw, ph, bgra) = PngCodec.DecodeToBgra32(File.ReadAllBytes(fullPng));
                if (pw != img.Width || ph != img.Height)
                {
                    log.Error($"[DDS Pack] ERROR in {stem}/full.png: size {pw}x{ph} != {img.Width}x{img.Height}");
                    errorCount++;
                    continue;
                }
                img.BlitBgra(0, 0, pw, ph, bgra);
            }

            if (spPngs.Length > 0)
            {
                if (!bmpAtlases.TryGetValue(stem, out var bmpAtlas))
                {
                    log.Error($"[DDS Pack] ERROR: No BMP_*.BIN found for '{stem}'.");
                    errorCount++;
                    continue;
                }
                var bySafe = bmpAtlas.Sprites.ToDictionary(s => s.SafeFileName, StringComparer.OrdinalIgnoreCase);

                foreach (string pngPath in spPngs)
                {
                    string safeName = Path.GetFileNameWithoutExtension(pngPath);
                    if (!bySafe.TryGetValue(safeName, out var sp))
                    {
                        log.Error($"[DDS Pack] ERROR in {stem}: sprite '{safeName}' not found in {bmpAtlas.BinFileName}.");
                        errorCount++;
                        continue;
                    }
                    var (pw, ph, bgra) = PngCodec.DecodeToBgra32(File.ReadAllBytes(pngPath));
                    if (pw != sp.Width || ph != sp.Height)
                    {
                        log.Error($"[DDS Pack] ERROR in {stem}/{safeName}.png: size {pw}x{ph} != {sp.Width}x{sp.Height}");
                        errorCount++;
                        continue;
                    }
                    img.BlitBgra(sp.X1, sp.Y1, sp.Width, sp.Height, bgra);
                    totalSpritesPatched++;
                }
            }

            byte[] packedBuf = DdsCodec.Encode(img);
            bool changed = !origBuf.AsSpan().SequenceEqual(packedBuf);
            if (!onlyChanged || changed)
            {
                string dst = Path.Combine(paths.DistDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.WriteAllBytes(dst, packedBuf);
                produced.Add((relPath, changed));
            }
            packedAtlases++;
        }

        if (packedAtlases > 0)
            log.Info($"  [DDS] Packed {packedAtlases} UI atlas(es) ({totalSpritesPatched} sprite slice(s) applied)");

        return errorCount;
    }

    public static int RunPackOnly(RepoPaths paths, string gameDir, bool deploy, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        int v = RunValidate(paths, gameDir, log);
        if (v != 0) return v;

        Directory.CreateDirectory(paths.DistDir);
        var produced = new List<(string RelPath, bool Changed)>();
        int errs = PackDdsIntoDist(paths, gameDir, onlyChanged: true, produced, log);
        if (errs > 0) return 1;

        if (produced.Count == 0)
        {
            log.Info("[DDS Pack] No modified DDS atlases found under l10n/dds/.");
            return 0;
        }

        log.Info($"[DDS Pack] Wrote {produced.Count} DDS file(s) to {Path.Combine(paths.DistDir, "int6x4")}");

        if (deploy)
        {
            string backupRoot = Path.Combine(gameDir, "_zh_cn_backup");
            foreach (var (relPath, _) in produced)
            {
                string norm = relPath.Replace('/', Path.DirectorySeparatorChar);
                string targetPath = Path.Combine(gameDir, norm);
                string backupPath = Path.Combine(backupRoot, norm);

                if (!File.Exists(backupPath))
                {
                    byte[] stockBuf = RepoPaths.ReadStockFile(gameDir, relPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    File.WriteAllBytes(backupPath, stockBuf);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                File.Copy(Path.Combine(paths.DistDir, norm), targetPath, overwrite: true);
            }
            log.Info($"[DDS Deploy] Deployed {produced.Count} DDS file(s) to {Path.Combine(gameDir, "int6x4")} (stock backups in {backupRoot}).");
        }

        return 0;
    }
}
