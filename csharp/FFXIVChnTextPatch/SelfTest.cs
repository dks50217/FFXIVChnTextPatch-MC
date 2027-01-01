using System.Text;
using FFXIVChnTextPatch.Core;

namespace FFXIVChnTextPatch;

/// <summary>`FFXIVChnTextPatch.exe --selftest`：核心二進位邏輯的最小驗證，結果寫到 selftest.log。
/// 回傳失敗數，App 用它當 process exit code，CI 才能判定成敗。</summary>
public static class SelfTest
{
    public static int Run()
    {
        var log = new StringBuilder();
        int failed = 0;

        void Check(string name, bool ok)
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}");
            if (!ok) failed++;
        }

        // 1. FFCRC 與 Java 版輸出一致（比對值由原版 FFCRC.java 產生）
        var crcVectors = new (string Input, int Expected)[]
        {
            ("common/font", 1713442675),
            ("axis_12.fdt", -1447579230),
            ("exd", -476350055),
            ("root.exl", 1370848956),
            ("exd/item_0_ja.exd", -1235084413),
            ("exd/quest/000/clshrv001_00003.exh", 434756717),
        };
        foreach (var (input, expected) in crcVectors)
            Check($"FFCRC(\"{input}\") == {expected}",
                FFCRC.ComputeCRC(Encoding.UTF8.GetBytes(input)) == expected);

        // 2. zlib raw deflate round-trip
        var rnd = new Random(42);
        var data = new byte[40000];
        rnd.NextBytes(data);
        for (int i = 0; i < 20000; i++) data[i] = (byte)(i % 7); // 一半可壓縮
        var decompressed = SqPackZlib.Decompress(SqPackZlib.Compress(data), data.Length);
        Check("SqPackZlib round-trip", decompressed.AsSpan().SequenceEqual(data));

        // 3. EXDFBuilder → EXDFFile round-trip
        var entries = new Dictionary<int, byte[]>
        {
            [5] = Encoding.UTF8.GetBytes("hello\0pad."),
            [1] = new byte[] { 0, 0, 0, 4, 1, 2, 3, 4, 0, 0, 0, 0 },
            [42] = new byte[] { 9, 9, 9, 9 },
        };
        var exdBytes = new EXDFBuilder(entries).BuildExdf();
        var parsed = new EXDFFile(exdBytes).Entries;
        Check("EXDF build/parse round-trip",
            parsed.Count == entries.Count &&
            entries.All(kv => parsed.TryGetValue(kv.Key, out var v) && v.AsSpan().SequenceEqual(kv.Value)));

        // 4. BinaryBlockBuilder → SqPackDatFile round-trip（多區塊，>16000 bytes）
        var block = new BinaryBlockBuilder(data).BuildBlock();
        var tmp = Path.Combine(Path.GetTempPath(), "ffxivpatch-selftest.dat");
        File.WriteAllBytes(tmp, block);
        try
        {
            using (var dat = new SqPackDatFile(tmp))
            {
                var extracted = dat.ExtractFile(0);
                Check("BinaryBlock build/extract round-trip", extracted.AsSpan().SequenceEqual(data));
                Check("Block 128-byte alignment", block.Length % 128 == 0);
            }

            // PatchService 漢化中會以 ReadWrite 開著 dat 檔，ExtractFile 必須仍能讀（sharing violation 回歸測試）
            bool sharingOk;
            try
            {
                using var writeHandle = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite);
                using var dat = new SqPackDatFile(tmp);
                sharingOk = dat.ExtractFile(0).AsSpan().SequenceEqual(data);
            }
            catch (IOException) { sharingOk = false; }
            Check("ExtractFile with concurrent ReadWrite handle", sharingOk);
        }
        finally
        {
            File.Delete(tmp);
        }

        // type 4 表頭記的像素大小，16-bit 和 32-bit 都要對
        foreach (var (format, pixels) in new[] { (0x1440, 8), (0x1450, 16) })
        {
            var tex = new byte[80 + pixels]; // 2x2，表頭 80 bytes
            BitConverter.GetBytes((short)format).CopyTo(tex, 4);
            (tex[8], tex[10], tex[14], tex[28]) = (2, 2, 1, 80);
            Check($"Tex 區塊解壓大小（格式 0x{format:x}）",
                BitConverter.ToInt32(new TexBlockBuilder(tex).BuildBlock(), 32) == pixels);
        }

        // 一張 .tex 有 4 層，層號從 0 起：7 在第 2 張，8 在第 3 張
        foreach (var (layer, texNo) in new[] { (7, 2), (8, 3) })
        {
            var fdt = new byte[32 + 32 + 16];
            (fdt[8], fdt[36], fdt[70]) = (32, 1, (byte)layer);
            Check($"Fdt 圖層 {layer} 在第 {texNo} 張貼圖", PatchService.FdtMaxTex(fdt) == texNo);
            Check("Fdt 不完整回 null", new[] { 0, 11, 39, 70 }.All(n => PatchService.FdtMaxTex(fdt[..n]) == null));
        }

        // 5. Config properties 跳脫 round-trip
        Check("Config path unescape",
            TestConfigUnescape(@"D\:\\FF14\\SquareEnix\\FINAL FANTASY XIV - A Realm Reborn",
                @"D:\FF14\SquareEnix\FINAL FANTASY XIV - A Realm Reborn"));

        // PatchedStamp 這種含 : 和 | 的值必須存得回來，否則狀態列會永遠誤報「檔案被更動」
        Check("Config 存檔 round-trip（含 : 與 |）",
            TestConfigRoundTrip("123456:638900000000000000|789:638900000000000001"));

        // SheetSig：只收 Sheet 標籤的參數，排版與 If 分支長度的變動不能影響簽章
        const string sheetJa = "<hex:02282BFF10>CSBonusTextData<hex:FF17><hex:022813FF0E>CSBonusSeason<hex:E8021003><hex:0103>終了まで";
        const string sheetCn = "<hex:02282BFF10>CSBonusTextData<hex:FF17><hex:022813FF0E>CSBonusSeason<hex:E8020B03><hex:0103>結束前";
        Check("SheetSig 取出 Sheet 參照",
            SheetSig.Of(sheetJa) == "02282BFF10|FF17|022813FF0E|E8021003|0103");
        Check("SheetSig 抓到欄號被改掉（Addon 15919 的實際 bug）",
            SheetSig.Of(sheetJa) != SheetSig.Of(sheetCn));
        // If 的分支長度（FF46/FF3A、90/7E）本來就會隨譯文長度變，不該進簽章
        Check("SheetSig 忽略 If 分支長度與純文字",
            SheetSig.Of("<hex:020890E4E80503FF46>到達で開放<hex:02280FFF0A>PlaceName<hex:E8060103>")
            == SheetSig.Of("<hex:02087EE4E80503FF3A>抵達後開放<hex:02280FFF0A>PlaceName<hex:E8060103>"));
        Check("SheetSig 無 Sheet 標籤回空字串",
            SheetSig.Of("純文字<hex:02100103>換行") == "");

        // 6. exd-names.csv 載入與各種表名形式的查詢
        Check("ExdNames lookup (Item)", ExdNames.Describe("Item") == "道具");
        Check("ExdNames lookup (EXD/Item.EXH)", ExdNames.Describe("EXD/Item.EXH") == "道具");
        Check("ExdNames folder fallback (quest/000/x)", ExdNames.Describe("quest/000/ClsArc011_00021") == "任務對話");
        Check("ExdNames folder/sheet name collision (Quest vs quest/)", ExdNames.Describe("Quest") == "任務");
        Check("ExdNames unknown passthrough", ExdNames.Label("NoSuchSheet") == "NoSuchSheet");

        // 7. RawexdMerge 逐格合併規則
        string mLo = "key,0,1\n#,Name,Desc\noffset,0,4\nint32,str,str\n0,已翻,\n1,,\n3,本地獨有,x\n";
        string mUp = "key,0,1\n#,Name,Desc\noffset,0,4\nint32,str,str\n0,上游改進,上游補\n1,新翻,\n2,新列,y\n";
        var mr = RawexdMerge.Merge(mLo, mUp, "\n");
        Check("Merge 本地非空保留 + 空格補上游", mr.Merged.Contains("0,已翻,上游補") && mr.Merged.Contains("1,新翻,"));
        Check("Merge 上游新列", mr.Merged.Contains("2,新列,y") && mr.NewRows == 1);
        Check("Merge 本地獨有列附加檔尾", mr.Merged.TrimEnd().EndsWith("3,本地獨有,x"));
        Check("Merge 補格計數", mr is { Filled: 2, HeadersChanged: false });
        Check("Merge 註解列原樣保留", mr.Merged.Contains("#,Name,Desc"));

        string mQuoted = "key,0\n#,Name\noffset,0\nint32,str\n0,\"a,\"\"b\"\"\n換行\"\n";
        var mrQ = RawexdMerge.Merge(mQuoted, mQuoted, "\n");
        Check("Merge 引號欄位 round-trip",
            RawexdMerge.Parse(mrQ.Merged).Last(x => x.Fields != null).Fields![1] == "a,\"b\"\n換行");

        var mrAlign = RawexdMerge.Merge(
            "key,0,1\n#,A,B\noffset,0,4\nint32,str,str\n0,甲,乙\n",
            "key,0,1,2\n#,A,New,B\noffset,0,2,4\nint32,str,str,str\n0,x,新欄,y\n", "\n");
        Check("Merge 跨版本 offset 欄位對齊", mrAlign.Merged.Contains("0,甲,新欄,乙") && mrAlign.HeadersChanged);

        // 7a. 上游中間插列時按 offset-0 的 TEXT-id 配對，整條不位移（CtsWks 類漂移的根因防護）。
        //     位序配對會把 ID_NEW 那列吃成 "1,ID_B,乙"；id 配對則各自對回、ID_NEW 為新列。
        var mrId = RawexdMerge.Merge(
            "key,0,1\n#,,\noffset,0,4\nInt32,String,String\n0,ID_A,甲\n1,ID_B,乙\n2,ID_C,丙\n",
            "key,0,1\n#,,\noffset,0,4\nInt32,String,String\n0,ID_A,a\n1,ID_NEW,n\n2,ID_B,b\n3,ID_C,c\n", "\n");
        Check("Merge 按 TEXT-id 配對（上游中間插列不位移）",
            mrId.Merged.Contains("0,ID_A,甲") && mrId.Merged.Contains("1,ID_NEW,n")
            && mrId.Merged.Contains("2,ID_B,乙") && mrId.Merged.Contains("3,ID_C,丙") && mrId.NewRows == 1);

        // 7a′. 無 id 欄（offset-0 為空）→ 退回位序配對，本地非空仍保留。
        var mrNoId = RawexdMerge.Merge(
            "key,0\n#,Name\noffset,0\nInt32,String\n0,\n1,本地\n",
            "key,0\n#,Name\noffset,0\nInt32,String\n0,\n1,上游\n", "\n");
        Check("Merge 無 id 欄退回位序", mrNoId.Merged.Contains("1,本地"));

        // 7a″. offset-0 本身就是被翻譯的中文欄（MateAuthorityCategory 這種）→ 不可當 id，
        //      否則跟上游只差一字的譯文會配不上，被當「本地獨有」重複附在檔尾。
        var mrTextCol = RawexdMerge.Merge(
            "key,0\n#,Name\noffset,0\nInt32,String\n1,甲\n2,管弦樂琴\n",
            "key,0\n#,Name\noffset,0\nInt32,String\n1,甲\n2,管絃樂琴\n", "\n");
        Check("Merge 中文欄不當 id（不重複附加列）",
            mrTextCol.Merged.Contains("2,管弦樂琴") && !mrTextCol.Merged.Contains("管絃"));

        // 7b. 漂移偵測：上游該 key 全空、本地有翻譯、該翻譯在上游別處出現、且上下鄰列未對齊 → 疑似錯位。
        string dUp = "key,0\n#,Name\noffset,0\nint32,str\n0,甲\n1,乙\n2,\n3,丙\n10,\n11,壬\n";
        string dLo = "key,0\n#,Name\noffset,0\nint32,str\n0,甲\n1,乙\n2,乙\n3,丙\n10,壬\n11,癸\n";
        var drift = LintTool.DetectDrift(dLo, dUp);
        //  key2=乙：上游空、乙在上游別處有，但上下(1,3)local 跟 upstream 都對齊 → 合理補白，不算 ✓
        //  key10=壬：上游空、壬在上游 key11 有，且 key11 上下不對齊(壬≠癸) → 真的位移 ✓
        Check("DetectDrift 上下對齊排除、位移才算", drift.SequenceEqual(new[] { 10 }));

        // 7c. 精確 id 漂移：上游為準，本地某 RowId 的 TEXT-id 對不上上游 → 該譯文貼錯列。
        //     本地把 ID_C 的譯文釘在 key2（上游 key2=ID_B）→ 報 key 2；key3 本地 ID_C=上游 ID_C 對齊不報。
        string idUp2 = "key,0,1\n#,,\noffset,0,4\nInt32,String,String\n0,ID_A,a\n1,ID_NEW,n\n2,ID_B,b\n3,ID_C,c\n";
        string idLo2 = "key,0,1\n#,,\noffset,0,4\nInt32,String,String\n0,ID_A,甲\n1,ID_B,乙\n2,ID_C,丙\n";
        Check("DetectIdDrift 抓 TEXT-id 對不上的 key", LintTool.DetectIdDrift(idLo2, idUp2).SequenceEqual(new[] { 1, 2 }));
        Check("DetectIdDrift 對齊時不誤報", LintTool.DetectIdDrift(idUp2, idUp2).Count == 0);

        // 7d. 重複 RowId：上游刪掉 TEXT_B 後，本地那列以舊 RowId 1 附在檔尾，跟上游的 key 1 撞號。
        Check("DuplicateKeys 抓撞號的 key", LintTool.DuplicateKeys(
            "key,0,1\n#,,\noffset,0,4\nInt32,String,String\n0,ID_A,甲\n1,ID_C,丙\n1,ID_B,乙\n")
            .SequenceEqual(new[] { 1 }));
        Check("DuplicateKeys 乾淨時回空", LintTool.DuplicateKeys(idUp2).Count == 0);
        // 無 id 欄的表不歸它管，回空
        Check("DetectIdDrift 無 id 欄回空",
            LintTool.DetectIdDrift("key,0\n#,Name\noffset,0\nInt32,String\n0,\n1,本地\n",
                                   "key,0\n#,Name\noffset,0\nInt32,String\n0,\n1,上游\n").Count == 0);

        // 8. ZhConvert 簡轉繁（單字、詞級消歧義、台灣異體字，各走到不同字典）
        Check("ZhConvert 單字", ZhConvert.S2Tw("汉化") == "漢化");
        Check("ZhConvert 詞級消歧義 (头发)", ZhConvert.S2Tw("头发") == "頭髮");
        Check("ZhConvert 台灣異體字 (麪→麵)", ZhConvert.S2Tw("麪") == "麵");
        Check("ZhConvert 台灣用語 (服务器→伺服器)", ZhConvert.S2Tw("服务器") == "伺服器");
        Check("ZhConvert 台灣用語一對多取第一 (菜单→選單)", ZhConvert.S2Tw("菜单") == "選單");
        Check("ZhConvert GP 詞彙表 (激活→啟動)", ZhConvert.S2Tw("激活") == "啟動");
        Check("ZhConvert GP 詞彙表 (几率→機率)", ZhConvert.S2Tw("几率") == "機率");
        Check("ZhConvert GP 引號規則 (‘→『)", ZhConvert.S2Tw("‘") == "『");
        Check("ZhConvert GP 英文名保護 (L’Heritier 不變)", ZhConvert.S2Tw("L’Heritier") == "L’Heritier");
        Check("ZhConvert ASCII/CSV 結構字元不動", ZhConvert.S2Tw("0,\"a\",汉") == "0,\"a\",漢");

        // 9. 已漢化檢查：譯文已在 EXD 裡才算；原文、純英文譯文都不算（與 Rust selftest 同一組案例）
        var exhBytes = new byte[32 + 4 + 8 + 2];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(exhBytes, 0x45584846); // "EXHF"
        System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(exhBytes.AsSpan(4), 3);  // version
        System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(exhBytes.AsSpan(6), 4);  // chunk size
        System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(exhBytes.AsSpan(8), 1);  // 1 個字串欄位（type 0, offset 0）
        System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(exhBytes.AsSpan(10), 1); // 1 頁
        System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(exhBytes.AsSpan(12), 1); // 1 種語言
        exhBytes[44] = 1;
        static byte[] Row(string s) => [0, 0, 0, 0, .. Encoding.UTF8.GetBytes(s), 0]; // chunk 的字串 offset = 0
        var guardRows = new Dictionary<int, byte[]> { [1] = Row("攻擊"), [2] = Row("防御"), [3] = Row("Hello") };
        var guardCsv = new Dictionary<int, string[]> { [1] = ["攻擊"], [2] = ["防禦"], [3] = ["Hello"] };
        Check("已漢化檢查：只抽含中文的譯文、逐格比對",
            PatchService.TranslatedCellsPresent(guardRows, new EXHFFile(exhBytes), new() { [0] = 0 }, guardCsv) == (2, 1));

        log.AppendLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllText(Path.Combine(AppEnv.BaseDir, "selftest.log"), log.ToString());
        return failed;
    }

    private static bool TestConfigRoundTrip(string value)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "ffxivpatch-selftest-rt.properties");
        try
        {
            File.WriteAllText(tmp, "#comment\n");
            Config.Load(tmp);
            Config.Set("PatchedStamp", value);
            Config.Save();
            Config.Load(tmp);
            return Config.Get("PatchedStamp") == value;
        }
        finally
        {
            File.Delete(tmp);
            Config.Load(AppEnv.P("conf", "global.properties")); // 還原正式設定
        }
    }

    private static bool TestConfigUnescape(string escaped, string expected)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "ffxivpatch-selftest.properties");
        File.WriteAllText(tmp, "#comment\nGamePath=" + escaped + "\n");
        try
        {
            Config.Load(tmp);
            return Config.Get("GamePath") == expected;
        }
        finally
        {
            File.Delete(tmp);
            Config.Load(AppEnv.P("conf", "global.properties")); // 還原正式設定
        }
    }
}
