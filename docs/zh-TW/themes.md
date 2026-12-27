# 面板主題製作指南

EdgeBar 的瀏海、膠囊、指示條、展開面板與彈出選單皆由「面板主題」控制，可在「**設定 › 面板主題**」切換。

| 類別 | 內建主題 |
| --- | --- |
| 基礎 | 跟隨系統、深色（預設）、淺色 |
| 更多主題 | **液態玻璃（Liquid Glass）**、One Dark Pro、GitHub Dark、GitHub Light、Dracula Official、Night Owl、海島假日、海島假日 2、像素方塊、電馭叛客：邊緣行者 |
| 自訂 | 存放於主題資料夾的 JSON 主題檔，可直接在設定建立、編輯與刪除 |

**液態玻璃（Liquid Glass）**採用即時柔霧背景、邊緣曲面放大折射、微色散與隨指標沿邊框滑移的雙側焦散高光，提供透明光學質感。

One Dark Pro、GitHub Dark／Light、Dracula Official 與 Night Owl 移植自開源 VS Code 主題（MIT 授權），完整授權聲明見 `ThirdPartyNotices.txt`。

## 在設定中調整色彩

在「**設定 › 面板主題 › 色彩**」中可直接修改背景、前景、強調色與進階色票，所有文字與圖形色票都會依 WCAG 對比規則自動檢查。修改完成後，點選「**儲存為新主題**」或「**覆寫目前主題**」即可生效。

## 主題檔案格式

- 主題資料夾：`%LOCALAPPDATA%\EdgeBar\themes`（可從設定頁面直接開啟）。
- 支援 `*.json` 或子資料夾內的 `theme.json`，允許 `//` 註解與尾隨逗號。
- 最小範例：

```json
{
  "id": "midnight-teal",
  "name": "Midnight Teal",
  "base": "dark",
  "colors": { "surface": "#04161A", "accent": "#2DD4BF", "clock": "#5EEAD4" }
}
```

完整範本可參考 [`theme-template.json`](../../src/EdgeBar.Core/Templates/theme-template.json)，包含所有支援的色彩鍵、應用程式欄位預設色（含 `muse`）、時鐘樣式、效果（`surfaceGradient`、`rimGradient`、`rimWidth`、`shadow*`、`scanlines`、`pixel`、`texture`、`decor`）與日夜切換欄位（`night`、`dusk`、`daylight`）。
