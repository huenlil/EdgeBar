# 支援的 AI 工具

EdgeBar 支援集中顯示多種 AI 程式設計工具的方案配額、重設倒數、今日／7 日 Token 用量與費用估算。每個欄位都可以分別指定「配額來源」與「統計應用」，最多同時顯示 7 個工具。

## 常見內建來源

| 工具 | 配額讀取方式 | 用量統計來源 |
| --- | --- | --- |
| Claude | 本機 Claude Code／Claude 桌面版登入狀態 | `%USERPROFILE%\.claude\projects\**\*.jsonl` |
| Codex | 本機 `%USERPROFILE%\.codex\auth.json` | 本機 `sessions` 與 `archived_sessions` |
| Antigravity | 執行中的桌面版／IDE 本機服務（127.0.0.1），或選配 `agy -p /usage` | `%USERPROFILE%\.gemini` 對話資料庫 |
| Cursor | 本機 `state.vscdb`（唯讀） | Cursor 官方帳戶用量介面 |
| ZCode / DeepSeek Harness / Kimi Code / OpenCode / Hermes / Command Code | 各自本機設定或 API 金鑰 | 各自本機資料庫或工作階段紀錄 |
| WorkBuddy / Qoder / QwenWork / TRAE / Doubao / Volcengine Ark / BytePlus ModelArk | 桌面登入或設定內授權登入 | 依工具支援情況讀取 |
| Muse | 於設定中透過瀏覽器登入 Muse 帳號 | — |
| API / 聚合站（Zhipu GLM、OpenRouter、New API、Sub2API 等） | 設定內填入站點網址與金鑰 | — |

## 自訂來源腳本

可在設定中新增「自訂」來源並撰寫 JavaScript 指令碼解析任何配額介面。腳本於無檔案與程序存取權限的沙盒內執行，詳細欄位與限制可參考設定頁的「編輯指令碼」範本與[資料與隱私權](privacy.md)。

## 費用估算說明

面板顯示的費用係依各服務回報金額或公開模型單價估算，供掌握用量高低參考；實際扣款以各服務商帳單為準。
