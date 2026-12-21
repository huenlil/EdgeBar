<div align="center">

<a href="README.md"><img src="https://img.shields.io/badge/English-3A3A3C?style=for-the-badge" alt="English"></a>
<a href="README.zh-TW.md"><img src="https://img.shields.io/badge/%E6%AD%A3%E9%AB%94%E4%B8%AD%E6%96%87-0A84FF?style=for-the-badge" alt="正體中文"></a>

<img src="docs/icon.png" width="96" alt="EdgeBar 圖示">

# EdgeBar

專為 Windows 11 設計的免安裝版（Portable）動態島工具，以 C# 與 WPF 原生開發，將 AI 程式設計配額、Agent 工作階段、應用程式 Dock、通知、音樂、系統監控、裝置電量、天氣與排程集中於螢幕頂端。<br>
分支自 [BrimDeck](https://github.com/MoFeng2223/BrimDeck)。

![平台](https://img.shields.io/badge/Windows%2011-x64-9CB9FF?style=flat-square)
![執行環境](https://img.shields.io/badge/.NET-10-98DBB0?style=flat-square)
[![授權條款](https://img.shields.io/badge/授權-Apache%202.0-E5A385?style=flat-square)](LICENSE)
![介面語言](https://img.shields.io/badge/介面-%E6%AD%A3%E9%AB%94%E4%B8%AD%E6%96%87%20%7C%20%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87%20%7C%20English-B9A8FF?style=flat-square)

<p><a href="#功能一覽">功能一覽</a> · <a href="#安裝與快速開始">安裝</a> · <a href="#從原始碼建置">建置</a> · <a href="#無痕移除">無痕移除</a> · <a href="#隱私權">隱私權</a> · <a href="#常見問題">常見問題</a> · <a href="#授權條款與致謝">授權</a> · <a href="README.md">English</a></p>

</div>

## 功能一覽

- **收合列**：提供瀏海（預設）、膠囊與指示條三種樣式，支援配額環、專輯封面、律動條、同步歌詞、時鐘、警示與精簡讀數；可拖曳調整、貼靠螢幕四邊或嵌入工作列，並支援依顯示器與前景程式切換樣式。
- **免安裝、可無痕移除**：解壓即用，內建一鍵清理系統痕跡與本機資料。
- **多語介面**：預設正體中文（臺灣），並內建簡體中文與英文語系。

| 模組 | 重點功能 | 文件 |
| --- | --- | --- |
| **AI 用量** | 最多 7 欄同時顯示 Claude、Codex、Cursor、Antigravity 等工具的額度進度條、重設倒數、今日／7 日 Token 與模型費用明細。 | [支援的工具](docs/zh-TW/ai-tools.md) |
| **應用程式 Dock** | 拖曳釘選應用程式、檔案或資料夾；格狀／清單／大圖示檢視與波浪放大；右上角 Dock 圖示可展開扇形快捷選單。 | [應用程式 Dock 與扇形選單](docs/zh-TW/dock.md) |
| **音樂** | 同步歌詞、播放控制、多播放器切換、音訊頻譜律動條、模糊封面／色暈背景與滑鼠／觸控板手勢。 | [支援的播放器](docs/zh-TW/music-players.md) |
| **系統監控** | 即時 CPU／各核心負載、GPU、記憶體、網路速率與合併上下傳總流量、磁碟讀寫與空間、功耗、電池、溫度、影格率與自訂預設組合。 | [系統監控](docs/zh-TW/system-monitor.md) · [增強感測器](docs/zh-TW/enhanced-sensors.md) |
| **裝置電量** | 無線滑鼠、鍵盤、耳機、控制器與 AirPods 電量，支援低電量門檻與選配續航時間預估。 | [支援的裝置](docs/zh-TW/devices.md) |
| **通知與 Agent** | 整合 Windows 通知與一鍵複製驗證碼，並追蹤 AI 程式設計 Agent 工作階段，可直接於動態島核准或回覆。 | [通知](docs/zh-TW/notices.md) · [Agent](docs/zh-TW/agents.md) |
| **排程與待辦** | 月曆、定時／重複行程、提醒、待辦事項與每日便利貼。 | [排程與待辦](docs/zh-TW/planner.md) |
| **天氣** | 即時氣溫、未來 2 小時每 5 分鐘降雨條、逐時／多日預報、點陣天空、警特報，支援選填臺灣中央氣象署（CWA）與和風天氣金鑰並由 Open-Meteo 補齊。 | [天氣](docs/zh-TW/weather.md) |
| **面板主題** | 內建深色、淺色、液態玻璃（即時柔霧、曲面折射與雙側焦散高光）、One Dark Pro、GitHub、Dracula、Night Owl、電馭叛客等主題與自訂編輯。 | [主題製作指南](docs/zh-TW/themes.md) |

## 安裝與快速開始

需要 **Windows 11（x64）**（Windows 10 2004 以上提供有限支援）與 **.NET 10 Desktop Runtime（x64）**。

1. 前往 [Releases](https://github.com/huenlil/EdgeBar/releases) 下載 `EdgeBar-<版本>-Portable-x64.zip`（或[從原始碼建置](#從原始碼建置)）。
2. 解壓縮後執行 `EdgeBar.exe`（內含 `EdgeBar.exe`、`EdgeBar.Sensors.exe`、`edgebar-cli.exe`、`EdgeBar.portable`、`LICENSE`、`ThirdPartyNotices.txt`）。
3. 若 Windows 出現 SmartScreen 提示，請點選「**更多資訊 → 仍要執行**」。
4. 滑鼠移至收合列即可展開（可於設定改為點擊展開）；左上角切換功能頁面、右上角 Dock 圖示展開扇形選單、齒輪圖示／右鍵／系統匣開啟設定。

設定與資料預設存於 `%LOCALAPPDATA%\EdgeBar`（可於「**設定 › 關於 › 資料儲存**」移動位置）。應用程式內更新會向 `update.json` 驗證大小與 SHA-256，並只取代 `EdgeBar.portable` 清單內的檔案。

## 從原始碼建置

需要 Windows x64 環境與 **.NET 10 SDK**：

```powershell
dotnet build EdgeBar.sln -c Release
./scripts/Build-Portable.ps1
```

測試套件、圖示產生與打包腳本詳見 [開發工具說明](docs/dev/tooling.md)。

## 無痕移除

前往「**設定 › 關於 › 系統清理與無痕移除**」：

- **立即清理**：移除 PATH、開機自動啟動、通知橫幅覆寫與感測器服務（保留個人設定）。
- **無痕移除…**：一併清除所有系統變更與本機資料並退出程式；最後刪除解壓資料夾即可完全無痕。

## 隱私權

- 僅於本機讀取既有登入狀態與用量紀錄，絕不修改帳號或上傳對話內容。
- 讀取的登入權杖僅存於記憶體；手動填入的 API 金鑰（如 CWA、和風天氣）皆以 Windows DPAPI 加密儲存於本機。
- 通知、排程、Dock 項目與裝置讀數皆僅存於本機。
- 詳見[資料與隱私權](docs/zh-TW/privacy.md)。

## 常見問題

**工具顯示「未連線」或「等待更新」怎麼辦？**
請確認該工具已於本機登入（例如 Antigravity 桌面版／IDE 正在執行或 CLI 已登入）。讀取不到資料時，EdgeBar 不會產生假數據。

**系統監控沒有 CPU 溫度或功耗？**
請於「**設定 › 增強感測器**」啟用感測器服務（已隨附 `EdgeBar.Sensors.exe`），或同時執行 HWiNFO／LibreHardwareMonitor。詳見[增強感測器](docs/zh-TW/enhanced-sensors.md)。

**無線裝置沒有顯示電量？**
請參閱[支援的裝置](docs/zh-TW/devices.md)確認連線方式與型號是否支援。

**Agent 工作階段沒有出現在動態島？**
請先在「**設定 › 通知 › Agent**」安裝對應工具的掛鉤（Hook），部分工具安裝後須於工具內信任（如 Codex 的 `/hooks`）。詳見[Agent](docs/zh-TW/agents.md)。

## 授權條款與致謝

採用 [Apache License 2.0](LICENSE) 授權，第三方元件聲明請見 [ThirdPartyNotices.txt](src/EdgeBar/ThirdPartyNotices.txt)。

- 分支自 MoFeng2223 的 [BrimDeck](https://github.com/MoFeng2223/BrimDeck)（Apache License 2.0）。
- 系統監控頁面改編自 [ftop](https://github.com/Nongfsq/ftop)（MIT 授權）。
- 天氣點陣天空樣式與 7×7 圖示移植自 [bilibili-margin](https://github.com/jiuyang5354/bilibili-margin)（MIT 授權），原作者改編自 [Weather Widget](https://21st.dev/@vijayksingh/components/weather)（MIT 授權）。
- 裝置電量協定致謝名單請見[支援的裝置](docs/zh-TW/devices.md#致謝)。
- 內建第三方應用程式與工具圖示皆為其各自擁有者之商標，不屬於 Apache License 2.0 授權範圍。
