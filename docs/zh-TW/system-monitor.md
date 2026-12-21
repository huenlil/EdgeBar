# 系統監控讀數

系統監控頁面即時顯示 CPU、GPU、記憶體、網路速率、合併上下傳總流量、磁碟讀寫與空間、整機功耗、筆電／平板電池、溫度、影格率與資源佔用最高的處理程序。

本頁面改編自 Nongfsq 的 macOS 系統監控 [ftop](https://github.com/Nongfsq/ftop)（MIT 授權）。

## 主要讀數來源

| 讀數 | 來源 |
| --- | --- |
| CPU 使用率與各核心負載 | Windows 效能計數器 |
| GPU 使用率與顯示記憶體 | Windows 圖形核心介面（多顯卡時可手動選擇） |
| 記憶體使用率 | Windows 記憶體資訊介面 |
| 網路速率與流量 | Windows 網路介面紀錄（支援合併上下傳速率與總流量） |
| 磁碟讀寫與空間 | Windows 磁碟機與效能計數器 |
| 整機功耗與電池 | Windows Energy Meter、電池介面與 NVIDIA `nvidia-smi.exe`（僅在使用中讀取） |
| 溫度（選配） | Windows ACPI／顯卡驅動／磁碟報告；亦可啟用[增強感測器](enhanced-sensors.md)或讀取 HWiNFO／LibreHardwareMonitor |
| 前景影格率（選配） | Windows 效能事件（需加入 `Performance Log Users` 群組） |

## 自訂版面與預設

在「**設定 › 系統監控 › 顯示與讀數**」中可自由勾選與排序顯示項目、調整配色，並可儲存收合／展開的自訂預設組合；未勾選的讀數不會被讀取以節省資源。
