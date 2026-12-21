# 增強感測器

在許多電腦上，Windows 不會直接提供 CPU 溫度或 CPU 功耗讀數。增強感測器透過開源驅動程式 [PawnIO](https://pawnio.eu) 與 EdgeBar 內建的感測器服務直接讀取處理器暫存器。

位置：**設定 › 增強感測器**。其他讀數來源請參閱[系統監控讀數](system-monitor.md)。

## 新增讀數

| 讀數 | Intel | AMD（Zen，17h–1Ah） |
| --- | --- | --- |
| CPU 溫度 | 封裝溫度（Package） | Tctl／Tdie |
| 分區溫度 | 各核心 | 各 CCD |
| CPU 功耗 | 封裝功耗、記憶體功耗 | 封裝功耗 |

獨立顯示卡與磁碟溫度不受影響，原本就不需 PawnIO。

## 啟用方式

1. **安裝 PawnIO**：點擊「安裝」，EdgeBar 會透過 `winget install --id namazso.PawnIO --exact --source winget` 進行安裝，請於 Windows 提權視窗中允許。若已完成安裝會顯示版本資訊。
2. **啟用感測器服務**：點擊「啟用」。免安裝版已於 `EdgeBar.exe` 旁隨附 `EdgeBar.Sensors.exe`，啟用時會註冊服務並下載 PawnIO 官方模組，僅需一次系統管理員確認。

## 安全性

- 服務安裝於 `C:\Program Files\EdgeBar Sensors`（僅系統管理員可修改），以 SYSTEM 權限執行並只讀取固定的溫度與功耗暫存器，不會寫入任何數值。
- 僅在系統監控頁面或收合列需要讀數時啟動，閒置約 1 分鐘自動停止，透過本機具名管道（Named Pipe）通訊。

## 停用與移除

- 在「**設定 › 增強感測器**」點擊「停用」即可移除服務與資料夾，或使用「**設定 › 關於 › 系統清理與無痕移除**」一併清理。
- 移除 PawnIO 可在同頁點擊解除安裝，或於「Windows 設定 › 應用程式」移除。請注意 FanControl、LibreHardwareMonitor 等工具可能也共用 PawnIO。

## 不啟用時的替代來源

EdgeBar 仍會讀取 Windows 內建介面，並支援直接讀取以下執行中的硬體監控工具：

- **HWiNFO**：開啟設定中的 Shared Memory Support。
- **LibreHardwareMonitor**：開啟 Options › Remote Web Server（預設連接埠 `8085`，僅連線至本機）。
