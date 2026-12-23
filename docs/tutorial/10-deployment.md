# 10 部署與環境設定

## 1. 環境需求

| 用途 | 需要 |
|---|---|
| 只使用程式 | 64 位元 Windows；發佈檔已包含 .NET，不必另外安裝 |
| 3D 檢視 | 支援 OpenGL 3.3 的顯示卡；不支援時顯示原因，其他功能照常 |
| 從原始碼建置 | Windows、.NET 10 SDK（10.0.100 以上的 10.0 版） |

不需要資料庫、伺服器、網路服務或任何金鑰。Core、Presenters 與 `LayerSmith.Tests` 的目標框架是 `net10.0`，不含 Windows 專屬部分；App 與 App.Tests 只能在 Windows 執行。

> 🔍 推斷：Core 理論上可在 Linux 或 macOS 編譯與測試（理由：目標框架不含 `-windows`；但從未實測）

## 2. 本機啟動

```powershell
git clone https://github.com/hn83320589/LayerSmith.git
cd LayerSmith
dotnet --version          # 應為 10.0.x
dotnet build -c Release
dotnet test -c Release
dotnet run -c Release --project src/LayerSmith.App
```

帶入檔案啟動：

```powershell
dotnet run -c Release --project src/LayerSmith.App -- samples/cube.stl
```

產生 50 萬面的大型模型（約 25 MB，不在 git 內）：

```powershell
dotnet run -c Release --project tools/LayerSmith.Samples -- generate samples --large
```

請用 Release 執行大型模型；效能結果都是以 Release 量測。

## 3. 設定項

設定都在程式的「設定」對話框修改，存成單一 JSON 檔：

```
%LocalAppData%\LayerSmith\profiles.json
```

沒有環境變數或連線字串。唯一的環境變數 `LAYERSMITH_SEED` 只供測試使用，見 [09 章](09-testing.md)。

### 3.1 列印設定（`src/LayerSmith.Core/Settings/PrintSettings.cs`）

| 欄位 | 預設 | 允許範圍 | 用途 |
|---|---|---|---|
| `FirstLayerHeight` | 0.3 | 0.05～1 mm | 首層高 |
| `LayerHeight` | 0.2 | 0.05～1 mm | 其餘各層高 |
| `LineWidth` | 0.45 | 0.1～2 mm | 線寬 |
| `WallCount` | 2 | 1～20 | 外牆圈數 |
| `TopLayers`、`BottomLayers` | 4 | 0～100 | 上下實心層數 |
| `InfillDensity` | 0.2 | 0～1 | 內部填充密度 |
| `SupportEnabled` | 是 | — | 是否加支撐 |
| `SupportAngle` | 45 | 0～85° | 由垂直方向量起，更斜才支撐 |
| `SupportGap` | 0.8 | 0～10 mm | 支撐與模型的水平距離 |
| `SupportSpacing` | 2.5 | 0.2～50 mm | 支撐線距 |
| `SeamAngle` | 90 | ±360° | 接縫朝向，90 為 +Y |
| 各種速度 | 20～60 | 1～1000 mm/s | 外牆 30、內牆 45、實心 45、填充 60、支撐 50、首層 20 |

### 3.2 印表機（`src/LayerSmith.Core/Settings/Profiles.cs`）

| 欄位 | 預設 | 用途 |
|---|---|---|
| `BedX`、`BedY`、`BedZ` | 220、220、250 mm | 列印範圍 |
| `TravelSpeed`、`ZSpeed` | 150、10 mm/s | 空移與 Z 軸速度 |
| `Acceleration` | 1000 mm/s² | 只用於估時 |
| `RetractLength`、`RetractSpeed` | 0.8 mm、35 mm/s | 回抽 |
| `RetractMinTravel` | 1.5 mm | 空移超過此值且穿越輪廓才回抽 |
| `StartGcode`、`EndGcode` | 加熱與歸零 | 可用 `{nozzle_temperature}` 與 `{bed_temperature}` |

`Acceleration` 不會寫成印表機指令，只以註解留在檔頭供回讀估時。要讓估計準確，請填入印表機實際的加速度。

### 3.3 材料

內建三種：PLA（205／60 °C）、PETG（235／80 °C）、ABS（245／100 °C）。可調直徑、密度、溫度、流量倍率與風扇轉速；風扇從第二層開始。

> **安全提醒**：第一次使用某台印表機前，先核對列印範圍與起始 G-code，並在旁監看首次列印。內建的起始 G-code 沒有擠料線，第一段外牆可能缺料。

## 4. 發佈

```powershell
dotnet publish src/LayerSmith.App -c Release -r win-x64 --self-contained -o artifacts/LayerSmith-win-x64
```

產生一個資料夾，整個複製到目標電腦即可執行。沒有安裝程式，也沒有自動更新；移除時刪掉資料夾與上述設定檔。

## 5. CI 流程

`.github/workflows/ci.yml` 在推送到 main、開 pull request 或手動觸發時執行。三個工作互不等待：

```mermaid
flowchart LR
    P["push／pull request"] --> T["test：建置與測試"]
    P --> F["performance：效能量測"]
    P --> R["publish：win-x64 與範例"]
    T --> TA["test-results"]
    F --> FA["performance 量測結果"]
    R --> RA["LayerSmith-win-x64"]
    R --> RB["LayerSmith-samples"]
```

- `performance` 設為 `continue-on-error`。共用 runner 的速度不穩定，結果只供參考，正式判定在本機執行。
- 權限只給 `contents: read`，即使某個 action 有問題，也無法改動 repo。
- 沒有自動部署到任何環境；使用者到 Actions 頁面下載產出的檔案。

> 📄 依據：`.github/workflows/ci.yml` 的註解；commit `9c2056b`

## 6. 常見問題

| 症狀 | 原因與處理 |
|---|---|
| 找不到相容的 SDK | `global.json` 要求 10.0.100 以上的 10.0 版；以 `dotnet --list-sdks` 確認 |
| 3D 區域只顯示文字 | 顯示卡或遠端桌面不支援 OpenGL 3.3；文字會說明原因，切片與 2D 預覽照常可用 |
| 啟動時說設定檔無法使用 | JSON 損毀或版本不符。原檔已備份在同一資料夾，檔名含 `invalid`；修好後改回原檔名即可 |
| 建置時一個警告就失敗 | 刻意如此（`TreatWarningsAsErrors`），請修正而不是關閉 |
| 在 PrusaSlicer 只看到一層 | 舊版輸出的檔案沒有相容註解；用 `c014161` 之後的版本重新匯出 |
| 性質測試突然只跑一個案例 | 忘了清除 `LAYERSMITH_SEED` |
| 新增的範例檔沒有出現在 git | `.gitignore` 的通用規則可能誤擋，用 `git check-ignore -v <檔案>` 查是哪一條 |
