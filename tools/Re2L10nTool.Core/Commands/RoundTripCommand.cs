using Re2L10nTool.Codecs;
using Re2L10nTool.Models;

namespace Re2L10nTool.Commands;

public static class RoundTripCommand
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Assertion failed: {message}");
    }

    public static int Run(string gameDir, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        log.Info("=== Running .NET 10 Lossless Round-Trip Verification ===");

        // 1. GBK codec
        {
            const string sample = "Restaurant Empire 2：法式松露鹅肝配黑胡椒汁（测试￥100、50%—“美食”……）";
            var enc = TextEncoding.EncodeGbk(sample);
            Require(enc.Errors.Count == 0, "GBK encode had errors");
            string dec = TextEncoding.DecodeGbk(enc.Bytes);
            Require(dec == sample, $"GBK decode mismatch: {dec}");
            log.Info($"  [PASS] GBK codec round-trip ({sample.Length} chars -> {enc.Bytes.Length} bytes)");
        }

        // 2. All 27 .txr files
        {
            string[] txrs = Directory.GetFiles(Path.Combine(gameDir, "resource"), "*.txr");
            foreach (string f in txrs)
            {
                string name = Path.GetFileName(f);
                byte[] orig = RepoPaths.ReadStockFile(gameDir, $"resource/{name}");
                var (buf, errs) = TxrCodec.Repack(orig, new Dictionary<int, string>());
                Require(errs.Count == 0, $"TXR errors in {name}");
                Require(orig.AsSpan().SequenceEqual(buf), $"TXR lossless mismatch: {name}");
            }
            Require(TxrCodec.ValidatePlaceholders("%2j{Jan|Feb} %1d, %3,4d", "%3,4d年%2j{一月|二月}%1d日").Count == 0,
                "Placeholder reordering should pass");
            Require(TxrCodec.ValidatePlaceholders("%2j{Jan|Feb} %1d", "%2j{一月|二月|三月} %1d").Count > 0,
                "Mismatched choice count should fail");
            log.Info($"  [PASS] All {txrs.Length} .txr files bit-exact round-trip + placeholder validator");
        }

        // 3. help.res
        {
            byte[] orig = RepoPaths.ReadStockFile(gameDir, "resource/help.res");
            var doc = ResTextCodec.ParseHelp(orig);
            var (buf, errs) = ResTextCodec.RepackHelp(orig, new Dictionary<string, HelpEntryJson>());
            Require(errs.Count == 0 && orig.AsSpan().SequenceEqual(buf), "help.res lossless mismatch");
            var (buf2, errs2) = ResTextCodec.RepackHelp(orig, new Dictionary<string, HelpEntryJson>
            {
                [doc.Entries[0].Code] = new() { Code = doc.Entries[0].Code, ZhTitle = "座椅布置", ZhDesc = "左键点击添加餐桌与椅子。" },
            });
            Require(errs2.Count == 0 && ResTextCodec.ParseHelp(buf2).Entries.Count == doc.Entries.Count, "help.res mutation failed");
            log.Info($"  [PASS] help.res bit-exact round-trip ({doc.Entries.Count} entries)");
        }

        // 4. All 12 tutorial/tut*.res
        {
            string[] tuts = Directory.GetFiles(Path.Combine(gameDir, "tutorial"), "*.res");
            foreach (string f in tuts)
            {
                string name = Path.GetFileName(f);
                byte[] orig = RepoPaths.ReadStockFile(gameDir, $"tutorial/{name}");
                var doc = ResTextCodec.ParseTutorial(orig);
                var (buf, errs) = ResTextCodec.RepackTutorial(orig, new Dictionary<string, string>());
                Require(errs.Count == 0 && orig.AsSpan().SequenceEqual(buf), $"tutorial lossless mismatch: {name}");
                var (buf2, errs2) = ResTextCodec.RepackTutorial(orig, new Dictionary<string, string>
                {
                    [doc.Entries[0].Id] = "欢迎来到 _Restaurant Empire 2_！\n\n点击_下一步_继续。",
                });
                Require(errs2.Count == 0 && ResTextCodec.ParseTutorial(buf2).Entries.Count == doc.Entries.Count,
                    $"tutorial mutation failed: {name}");
            }
            log.Info($"  [PASS] All {tuts.Length} tutorial/*.res files bit-exact round-trip");
        }

        // 5. opinion.res
        {
            byte[] orig = RepoPaths.ReadStockFile(gameDir, "resource/opinion.res");
            var entries = OpinionCodec.Parse(orig);
            var (buf, errs) = OpinionCodec.Repack(orig, new Dictionary<string, string>());
            Require(errs.Count == 0 && orig.AsSpan().SequenceEqual(buf), "opinion.res lossless mismatch");
            var (buf2, errs2) = OpinionCodec.Repack(orig, new Dictionary<string, string>
            {
                [entries[0].Id] = "这家餐厅的菜品实在太难吃了！",
            });
            Require(errs2.Count == 0 && buf2.Length == orig.Length && OpinionCodec.Parse(buf2).Count == entries.Count,
                "opinion.res mutation failed");
            log.Info($"  [PASS] opinion.res bit-exact round-trip ({orig.Length} bytes, {entries.Count} opinions)");
        }

        // 6. credits.res
        {
            byte[] orig = RepoPaths.ReadStockFile(gameDir, "resource/credits.res");
            var doc = ResTextCodec.ParseCredits(orig);
            var (buf, errs) = ResTextCodec.RepackCredits(orig, new Dictionary<string, string>());
            Require(errs.Count == 0 && orig.AsSpan().SequenceEqual(buf), "credits.res lossless mismatch");
            log.Info($"  [PASS] credits.res bit-exact round-trip ({doc.Entries.Count} lines)");
        }

        // 7. extracted_script.res
        {
            byte[] orig = RepoPaths.ReadStockFile(gameDir, "script/extracted/extracted_script.res");
            var doc = ResTextCodec.ParseExtractedScript(orig);
            var (buf, errs) = ResTextCodec.RepackExtractedScript(orig, new Dictionary<int, string>());
            Require(errs.Count == 0 && orig.AsSpan().SequenceEqual(buf), "extracted_script.res lossless mismatch");
            var (buf2, errs2) = ResTextCodec.RepackExtractedScript(orig, new Dictionary<int, string>
            {
                [0] = "真没想到我会这么说，但你做的 _",
            });
            Require(errs2.Count == 0 && ResTextCodec.ParseExtractedScript(buf2).Entries.Count == doc.Entries.Count,
                "extracted_script.res mutation failed");
            log.Info($"  [PASS] extracted_script.res bit-exact round-trip ({doc.Entries.Count} dialogs)");
        }

        // 8. STD.SET
        {
            byte[] orig = RepoPaths.ReadStockFile(gameDir, "resource/STD.SET");
            var parsed = StdSetCodec.Parse(orig);
            var tables = StdSetCodec.Whitelist.Select(s => StdSetCodec.ExtractTable(orig, parsed, s)).ToList();
            var (buf, errs, _) = StdSetCodec.Repack(orig, tables);
            Require(errs.Count == 0 && orig.AsSpan().SequenceEqual(buf), "STD.SET lossless mismatch");

            var recipeTbl = tables.First(t => t.Table == "RECIPE");
            recipeTbl.Entries[0].Zh = "奶油鲜草莓卷";
            var (buf2, errs2, patched) = StdSetCodec.Repack(orig, [recipeTbl]);
            Require(errs2.Count == 0 && buf2.Length == orig.Length && patched == 1, "STD.SET mutation failed");
            log.Info($"  [PASS] STD.SET bit-exact round-trip ({parsed.Count} tables, {StdSetCodec.Whitelist.Length} whitelisted)");
        }

        // 9. 38-byte index .res archives
        {
            string[] archives = ["campaign1.res", "campaign2.res", "scenario.res", "ccscript.res", "sscript.res"];
            foreach (string f in archives)
            {
                byte[] orig = RepoPaths.ReadStockFile(gameDir, $"resource/{f}");
                var entries = ResArchiveCodec.Parse(orig);
                byte[] repacked = ResArchiveCodec.Pack(entries);
                Require(orig.AsSpan().SequenceEqual(repacked), $"Archive lossless mismatch: {f}");
            }
            log.Info($"  [PASS] 38-byte index .res archives bit-exact round-trip ({archives.Length} archives)");
        }

        // 10. UI DDS (32-bit BGRA & 24-bit BGR) <-> PNG + BMP_*.BIN sprite crop/blit lossless round-trip
        {
            byte[] mmOrig = RepoPaths.ReadStockFile(gameDir, "int6x4/mainmenu.dds");
            var mmImg = DdsCodec.Parse(mmOrig);
            byte[] mmPng = PngCodec.EncodeBgra32(mmImg.Width, mmImg.Height, mmImg.BgraPixels, opaqueRgb24: false);
            var (pw, ph, pBgra) = PngCodec.DecodeToBgra32(mmPng);
            Require(pw == mmImg.Width && ph == mmImg.Height, "32bpp DDS->PNG size mismatch");
            mmImg.BlitBgra(0, 0, pw, ph, pBgra);
            Require(mmOrig.AsSpan().SequenceEqual(DdsCodec.Encode(mmImg)), "32bpp DDS lossless mismatch");

            var sprites = BmpBinCodec.Parse(RepoPaths.ReadStockFile(gameDir, "resource/BMP_MAINMENU.BIN"));
            var newF = sprites.First(s => s.Name.Equals("newF", StringComparison.OrdinalIgnoreCase));
            byte[] spCrop = mmImg.CropBgra(newF.X1, newF.Y1, newF.Width, newF.Height);
            byte[] spPng = PngCodec.EncodeBgra32(newF.Width, newF.Height, spCrop);
            var (sw, sh, sBgra) = PngCodec.DecodeToBgra32(spPng);
            Require(sw == newF.Width && sh == newF.Height, "Sprite PNG size mismatch");
            mmImg.BlitBgra(newF.X1, newF.Y1, sw, sh, sBgra);
            Require(mmOrig.AsSpan().SequenceEqual(DdsCodec.Encode(mmImg)), "Sprite blit lossless mismatch");

            byte[] c1Orig = RepoPaths.ReadStockFile(gameDir, "int6x4/Camp1.dds");
            var c1Img = DdsCodec.Parse(c1Orig);
            byte[] c1Png = PngCodec.EncodeBgra32(c1Img.Width, c1Img.Height, c1Img.BgraPixels, opaqueRgb24: true);
            var (cw, ch, cBgra) = PngCodec.DecodeToBgra32(c1Png);
            Require(cw == c1Img.Width && ch == c1Img.Height, "24bpp DDS->PNG size mismatch");
            c1Img.BlitBgra(0, 0, cw, ch, cBgra);
            Require(c1Orig.AsSpan().SequenceEqual(DdsCodec.Encode(c1Img)), "24bpp DDS lossless mismatch");

            log.Info($"  [PASS] UI DDS (32bpp BGRA + 24bpp BGR) <-> PNG & BMP_*.BIN ({sprites.Count} sprites) bit-exact round-trip");
        }

        log.Info("\n=== ALL .NET 10 ROUND-TRIP TESTS PASSED (100% BIT-EXACT) ===");
        return 0;
    }
}
