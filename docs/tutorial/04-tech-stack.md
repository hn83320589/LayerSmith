# 04 技術選型

版本以各專案檔（csproj）、`global.json` 與 `.github/workflows/ci.yml` 為準。

## 1. 總表

| 技術 | 版本 | 用途 | 選用理由 | 替代方案 |
|---|---|---|---|---|
| .NET／C# | `net10.0`，SDK 10.0.100 起（`latestFeature`） | 全部程式 | 📄 需求書指定 | — |
| WinForms | 隨 .NET 10 | 桌面畫面 | 📄 需求書指定，並排除 WPF、WinUI、MAUI、Avalonia、Uno | WPF（資料繫結較強，但不符需求） |
| OpenTK.GLControl | 4.0.2（帶入 OpenTK 4.9.3） | 在 WinForms 內顯示 OpenGL 3D 畫面 | 📄 需求書指定；OpenTK 5 仍是預覽版，不採用（`docs/01-系統分析與架構.md` 第 4 節） | SharpGL、Silk.NET |
| GDI+（`System.Drawing`） | 隨 .NET 10 | 逐層 2D 預覽 | 📄 需求書指定 | SkiaSharp、Direct2D |
| Clipper2 | 2.0.0 | 多邊形布林與偏移 | 📄 需求書只允許在這兩項使用 | NetTopologySuite、自行實作 |
| System.Text.Json | 隨 .NET 10 | 設定檔、範例預期值 | 🔍 推斷：內建，不必增加套件（理由：未見文件說明） | Newtonsoft.Json |
| xunit.v3 | 4.0.4 | 測試 | 📄 需求書指定 xUnit | NUnit、MSTest |
| Microsoft.Testing.Platform | 由 `global.json` 指定 | `dotnet test` 的執行器 | 📄 .NET 10 搭配 xunit.v3 4.x 的要求（`docs/01-系統分析與架構.md` 第 4 節） | VSTest |
| GitHub Actions | `windows-latest` | 建置、測試、發佈 | 📄 驗收標準 25 | — |

除了 Clipper2、OpenTK.GLControl 與 xunit.v3，專案沒有其他直接引用的套件。

## 2. 哪些東西刻意自己寫

需求書規定，除了多邊形布林與偏移，演算法都要自行實作：

> 📄 依據：README「只有多邊形的布林與偏移使用 Clipper2，並封裝在 `Region`；其餘演算法皆自行實作」

| 自行實作 | 常見的現成品 | 位置 |
|---|---|---|
| STL／OBJ 讀取 | AssimpNet | `src/LayerSmith.Core/Import/` |
| 網格修復 | geometry3Sharp、CGAL | `src/LayerSmith.Core/Repair/` |
| 多邊形三角化（割耳法） | Clipper2 內建的三角化 | `src/LayerSmith.Core/Geometry/PolygonTriangulator.cs` |
| 射線與相交查詢（BVH） | 各種幾何函式庫 | `src/LayerSmith.Core/Geometry/TriangleBvh.cs` |
| 性質測試工具 | FsCheck、CsCheck | `tests/LayerSmith.Tests/Support/Property.cs` |

性質測試工具只有約 45 行，卻保留了最重要的功能：失敗時印出種子，可單獨重跑。它沒有「自動縮小反例」（shrinking），這是自己寫的代價。

> 📄 依據：`docs/01-系統分析與架構.md` 第 8 節「性質測試使用自製的小型工具，不加套件」

## 3. 編譯設定

`Directory.Build.props` 套用到所有專案：

| 設定 | 效果 |
|---|---|
| `Nullable` 啟用 | 可為 null 的地方必須寫明 |
| `TreatWarningsAsErrors` | 警告直接擋下建置，不會慢慢累積 |
| `Deterministic` | 相同原始碼產生相同組件 |
| `NeutralLanguage` 為 zh-TW | 標明組件的預設語言 |

測試專案唯一停用的警告是 xUnit1051，並在專案檔內註明原因：測試要刻意驗證「不傳取消權杖」的預設行為。**停用警告要連同理由寫在同一處**，這是好習慣。

## 4. 版本注意事項

- **Clipper2 的 C# 版已停止維護。** 📄 `docs/01-系統分析與架構.md` 第 4 節：作者退出維護，接手者只續做 C++ 版。因應方式是鎖定 2.0.0、集中封裝在 `Region`、只用布林與偏移，並以性質測試把關。
- **OpenTK.GLControl 4.0.2 的目標框架是 .NET Core 3.1。** 📄 因此在第一個里程碑就先實測能否在 .NET 10 執行，而不是等到做畫面時才發現。這是「先處理最大的不確定性」的做法。
- **GitHub Actions 以 commit SHA 鎖定版本**，而不是 `@v7` 這類可移動的標籤。🔍 推斷：避免標籤被改指到其他內容（理由：每個 `uses` 都是完整 SHA 並以註解標明版本；文件未記載原因）。

## 5. 特別好用的語言功能

讀程式碼時會反覆遇到，先認得會快很多：

| 功能 | 例子 | 用途 |
|---|---|---|
| `record` 與 `with` | `path with { Points = [.. path.Points.Reverse()] }` | 不可變物件的局部更新 |
| 主要建構函式 | `class TimeEstimator(double acceleration)` | 少寫欄位宣告與指派 |
| 集合運算式 | `[.. ring[seam..], .. ring[..seam]]` | 一行完成環狀旋轉 |
| 屬性模式 | `Preview is { Outcome.ExportError: null }` | 同時檢查非 null 與條件 |
| 例外過濾器 | `catch (Exception ex) when (ErrorText.IsExpected(ex))` | 只接住預期的錯誤 |
| `Span<T>` | `LayerBuckets.TrianglesOf()` | 傳回陣列的一段而不複製 |
