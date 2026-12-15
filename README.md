# FFXIV Translation Patch Tool

FFXIV 國際服的繁體中文漢化工具。

![程式畫面](docs/app1.png)

相較於上游原版：
1. 針對 5.5X 以後版本修正中文字庫補丁。
2. 只支援 CSV 模式（修改過的 SaintCoinach 輸出），中國服檔案 / 漢化覆蓋檔模式已移除。
3. 刪除原版 exe 中與 teemo 連線的部分。
4. 以 Rust 重寫，漢化速度約為 C# 版的 4 倍。

## 授權與溯源

本專案以 [GNU GPLv3](LICENSE) 授權，移植自 [GpointChen/FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP)（Java Swing 版，前身為 yumao 的 FFXIVChnTextPatch，2019-09-01 開源）。Java 原始碼可在本 repo 的 git 歷史（`dotnet10-upgrade` 分支之前的 `src/`）或上游專案取得。

- `resource/rawexd/` 部分合併自 [Souma-Sumire/FFXIVChnTextPatch-Souma](https://github.com/Souma-Sumire/FFXIVChnTextPatch-Souma)（GPL-3.0，簡體），經簡轉繁、台灣用語轉換，並由本專案人工修訂。
- `resource/opencc/` 取自 [OpenCC](https://github.com/BYVoid/OpenCC)（Apache-2.0）；`GPPhrases.txt` 是 GP 版的 FFXIV 簡繁例外詞彙表（GPLv3）。

## 下載與使用

[Release](https://github.com/dks50217/FFXIVChnTextPatch-MC/releases) 有兩種檔案，擇一即可。

### A. 用 exe 自己漢化（可還原、可更新翻譯）

下載 `FFXIVChnTextPatch.exe` 直接執行（Windows 10/11，約 8MB，免安裝）。第一次執行會提示下載翻譯檔，按一下就好。

1. 首次啟動會進入「漢化設置」
2. 「遊戲路徑」：選 FFXIV 遊戲根目錄（裡面要有 `game/ffxiv_dx11.exe`）
3. 「原始語言」：選日文（覆蓋其他語言不保證沒問題）
4. 視需求勾選「替換字體」「替換文本」，點「確認」
5. 回主畫面點「漢化」。漢化前會自動備份到 `backup/`，「還原」隨時可用

> 字體檔（`resource/font`，約 248MB）不會自動下載。要替換字體，請從本 repo 下載 `resource/font` 放到程式旁。

- 遊戲更新前先「還原」，更新完再漢化一次。
- 已漢化過的檔案不能再漢化一次，否則備份會被蓋掉。被拒絕時先「還原」；還原也被拒絕，就用官方啟動器的「檔案修復」取回原版再漢化。
- 「更新翻譯 CSV」從 [Souma 上游](https://github.com/Souma-Sumire/FFXIVChnTextPatch-Souma) 補上新翻譯（需要 git），本地已有的翻譯不會被蓋掉。合併前會備份到 `backup/rawexd-before-update.zip`。
- 出問題請附上程式旁的 `debug.log`。

### B. 直接套用漢化好的檔案（最快，不能用工具還原）

下載 `YYYYMMDDXX_CHT.zip`，把裡面六個檔案覆蓋到：

```
<遊戲根目錄>\game\sqpack\ffxiv\
```

覆蓋前請自行備份。這種方式不能用程式的「還原」，要回到原版請用官方啟動器的「檔案修復」。

## 編譯

需要 Rust stable：

```bash
cd rust
cargo build --release
```

`rust\target\release\` 會產出兩個單一 exe：

- `FFXIVChnTextPatch.exe`：操作畫面，也就是發佈的那個 exe，只支援 Windows。
- `ffxiv_chn_text_patch.exe`：命令列，給腳本和 CI 用，要在終端機裡加指令執行：

```powershell
.\rust\target\release\ffxiv_chn_text_patch.exe --selftest
```

程式從執行檔位置往上找 `conf/global.properties` 當基準目錄。命令列沒有設定功能，請先在操作畫面設好，或直接編輯 `conf/global.properties`。

| 指令 | 作用 | 會改到的檔案 |
|------|------|------|
| `--patch` | 漢化（遊戲必須關閉） | 遊戲的六個 index/dat 檔，先備份到 `backup/` |
| `--rollback` | 從 `backup/` 還原 | 遊戲的六個 index/dat 檔 |
| `--update` | 更新翻譯 CSV（需要 git） | `resource/rawexd`，先備份成 zip |
| `--lint` | 檢查翻譯 CSV | `lint-report.txt` |
| `--sheetsig [base-ref]` | `Sheet` 標籤參照檢查 | `sheetsig-report.txt` |
| `--gensheetsig <目錄>` | 從 SaintCoinach 日文匯出產生參照表 | `resource/ja-sheetsig.txt.gz` |
| `--driftcheck` | 跟上游比對錯位（需要 git） | `rawexd-drift.txt` |
| `--hextags` | hex 標籤對照表 | `hextags-report.txt` |
| `--s2tw <檔案>` | 印出簡轉繁結果 | 不改檔 |
| `--selftest` | 核心邏輯自檢 | 不改檔 |

檢查類指令的結束碼是錯誤數，超過 255 以 255 計。

發版：在 GitHub 建立 Release、上傳 `_CHT.zip` 後發佈，CI 會自動編好 exe 附上去。翻譯檔放在固定的 [`rawexd-latest`](https://github.com/dks50217/FFXIVChnTextPatch-MC/releases/tag/rawexd-latest) Release，master 有更新時 CI 自動重新打包。

舊的 C# 版在 [`csharp/`](csharp/README.md)，已不再發行，兩版共用 `conf/`、`resource/`、`backup/`。Rust 版讀到非 UTF-8 的 CSV（舊工具產生的 Big5 檔）會直接回報失敗，這類檔案請先用 C# 版的 `--update` 修復。

## 翻譯資源

- `resource/rawexd/`：CSV 翻譯檔，一個 EXD 表一個檔。各檔對應遊戲哪裡，見 [Souma 版的 CSV 文件說明](https://github.com/Souma-Sumire/FFXIVChnTextPatch-Souma/wiki/CSV%E6%96%87%E4%BB%B6)。
- `resource/opencc/UserPhrases.txt`：自訂譯法，優先權最高，影響之後「更新翻譯 CSV」補進來的文字。
- `resource/font/`：替換字體（`.fdt` + `.tex`）。
- `conf/exd-names.csv`：表名對應的遊戲位置說明。設置頁可以勾選要跳過的表（即 `SkipFiles`）。
- `resource/ja-sheetsig.txt.gz`：日文原文的 `Sheet` 標籤參照表。譯文照陸版的參數會讓該介面閃退，`--sheetsig` 會抓出來。遊戲改版後要用 `--gensheetsig` 重產。
- 主畫面的「檢查翻譯 CSV」和「hex 標籤對照表」是給翻譯者用的，報告寫在 `lint-report.txt`、`hextags-report.txt`。

## 免責聲明（沿自原專案）

- 本程式以修改客戶端的方式載入中文資源，此舉違反官方規則，使用即表示自行承擔一切後果。
- 本專案僅供學習與技術交流使用，嚴禁任何商業用途。
