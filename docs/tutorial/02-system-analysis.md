# 02 系統分析

這一章說明需求如何變成系統行為：流程怎麼走、有哪些核心物件、哪些東西有狀態。

## 1. 主要流程

這張圖要看的重點是兩個「閘門」：模型有問題時一定先告知，輪廓無法封閉時一定擋下。

```mermaid
flowchart TD
    A["匯入 STL／OBJ"] --> B{"讀得懂嗎？"}
    B -- "否" --> B1["說明原因，例如截斷在哪裡"]
    B -- "是" --> C["檢查並自動修復"]
    C --> D["逐項列出：已修復／無法修復／提醒"]
    D --> E["擺放：移動、旋轉、縮放、貼平"]
    E --> F["背景切片，可取消"]
    F --> G{"輪廓都封閉且有路徑？"}
    G -- "否" --> G1["禁止匯出，說明是哪幾層"]
    G -- "是" --> H["逐層預覽、用量與時間"]
    H --> I{"有警告？"}
    I -- "有" --> J["匯出前確認一次"]
    I -- "沒有" --> K["匯出 G-code"]
    J --> K
```

三種訊息等級各有固定行為：

| 等級 | 例子 | 行為 |
|---|---|---|
| 錯誤 | 某層輪廓無法封閉、沒有任何可印的路徑 | 禁止輸出 |
| 警告 | 薄壁、小懸空、超出列印範圍、模型重疊 | 可輸出，但匯出前要確認 |
| 資訊 | 已合併頂點、由多個部分組成 | 只列入報告 |

> 📄 依據：`docs/01-系統分析與架構.md` 第 7 節「錯誤處理」

## 2. 核心使用情境

### 情境一：帶有小破洞的模型

- **前置條件**：程式已開啟，手上有一個 STL。
- **步驟**：選擇單位並匯入 → 左側列出「補好了 1 個破洞」→ 按「切片」→ 檢查預覽 → 匯出。
- **例外**
  - 破洞邊界超過 100 條邊：列為「無法修復」，點選後 3D 畫面移到該處並標紅。仍可切片，但受影響的層無法封閉時會禁止匯出。
  - 一次匯入多個檔案而其中一個壞掉：好的照常加入，壞的集中成一則錯誤訊息（`ModelPresenter.ImportAsync()`）。

### 情境二：切片途中改變主意

- **前置條件**：正在切片。
- **步驟**：使用者按取消，或直接移動模型、改設定、關閉視窗。
- **系統行為**：背景工作在下一個檢查點停止；磁碟上沒有半套檔案，同名舊檔維持原樣；改了輸入時，舊結果立即作廢。
- **例外**：變更剛好發生在工作完成的瞬間，來不及取消。這時以版本號比對，丟掉過期的結果並提示重新切片（`SlicePresenter.SliceAsync()`）。

### 情境三：檢視別人給的 G-code

- **前置條件**：手上有一個 G-code 檔。
- **步驟**：「開啟 G-code」→ 直接進入預覽步驟，可拖曳層數與層內進度。
- **例外**：含弧線指令或英吋單位時報錯並指出行號；沒有標示路徑種類時以「未分類」顯示並警告。

## 3. 領域模型

這張圖要看的重點是資料如何一站一站變形：每一站都產生新的不可變物件，不回頭修改前一站。

```mermaid
classDiagram
    class Mesh {
        +Vec3[] Vertices
        +Triangle[] Triangles
    }
    class RepairedModel {
        +int[] ShellOf
        +int[] EdgeIds
        +double Volume
    }
    class RepairReport {
        +bool HasUnfixedIssues
    }
    class MeshIssue {
        +IssueKind Kind
        +IssueStatus Status
        +string Message
    }
    class ModelEntry {
        +ModelPlacement Placement
        +Mesh PlacedMesh
    }
    class SliceRequest
    class SliceOutcome {
        +double Seconds
        +string ExportError
    }
    class SliceIssue {
        +bool BlocksExport
    }
    class PrintPlan {
        +double FilamentMm
    }
    class PlannedLayer {
        +int Z
    }
    class PlannedPath {
        +PathKind Kind
        +GridPoint[] Points
        +bool RetractBefore
    }
    RepairedModel *-- Mesh
    RepairedModel *-- RepairReport
    RepairReport *-- MeshIssue
    ModelEntry o-- RepairedModel
    SliceRequest o-- RepairedModel
    SliceOutcome o-- SliceRequest
    SliceOutcome *-- PrintPlan
    SliceOutcome *-- SliceIssue
    PrintPlan *-- PlannedLayer
    PlannedLayer *-- PlannedPath
```

兩個容易忽略的細節：

- `MeshIssue` 帶有 `Locations`（一組折線），所以「修不了」不只是一句話，畫面能帶使用者到現場。
- `SliceOutcome` 內含當時的 `SliceRequest`。匯出時用的是**切片當下**的印表機與材料，不是畫面上目前的選擇，兩者不可能錯配。

## 4. 狀態轉換

### 4.1 背景工作

重點：取消、失敗、完成三條路最後都回到閒置，且只有完成會產生結果。

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Running : 按下切片或匯出
    Running --> Running : 回報進度
    Running --> Completed : 做完
    Running --> Cancelled : 取消、改了輸入、關閉視窗
    Running --> Failed : 可預期的錯誤
    Completed --> Idle
    Cancelled --> Idle
    Failed --> Idle
```

實作上沒有 `enum` 狀態機，而是以 `SlicePresenter` 的 `_running` 欄位（`CancellationTokenSource?`）是否為 `null` 表示，並由 `RunAsync()` 的 `finally` 保證回到閒置。狀態只有兩種時，這樣比另立列舉更不容易出現互相矛盾的組合。

### 4.2 切片結果的有效性

重點：任何輸入變更都會讓結果失效，但從檔案開啟的 G-code 不受影響。

```mermaid
stateDiagram-v2
    [*] --> None
    None --> Sliced : 切片完成
    None --> Loaded : 開啟 G-code
    Sliced --> None : 移動模型或修改設定
    Sliced --> Sliced : 重新切片
    Sliced --> Loaded : 開啟 G-code
    Loaded --> Sliced : 切片完成
```

這個規則集中在 `Workspace.Invalidate()`：`PreviewContent.Outcome` 不是 `null` 才清掉。

> 📄 依據：`docs/01-系統分析與架構.md` D23「避免匯出與畫面不符的檔案」

## 5. 需求追溯表

| 需求 | 主要實作 | 主要測試 |
|---|---|---|
| FR-01 匯入 | `src/LayerSmith.Core/Import/StlReader.cs`、`src/LayerSmith.Core/Import/ObjReader.cs` | `tests/LayerSmith.Tests/Import/StlReaderTests.cs` |
| FR-02、03 檢查修復 | `src/LayerSmith.Core/Repair/MeshRepairer.cs` | `tests/LayerSmith.Tests/Repair/MeshRepairerTests.cs`、`tests/LayerSmith.Tests/Repair/OpenShellTests.cs` |
| FR-04、05 擺放 | `src/LayerSmith.Core/Placement/ModelPlacement.cs`、`src/LayerSmith.Core/Placement/PlacementChecker.cs` | `tests/LayerSmith.Tests/Placement/PlacementTests.cs` |
| FR-06 切層 | `src/LayerSmith.Core/Slicing/Slicer.cs`、`src/LayerSmith.Core/Slicing/ContourChainer.cs` | `tests/LayerSmith.Tests/Slicing/SlicingTests.cs` |
| FR-07、09 路徑與薄壁 | `src/LayerSmith.Core/Toolpaths/ToolpathGenerator.cs`、`src/LayerSmith.Core/Toolpaths/LineFiller.cs` | `tests/LayerSmith.Tests/Toolpaths/ToolpathTests.cs` |
| FR-08 支撐 | `src/LayerSmith.Core/Toolpaths/SupportGenerator.cs` | 同上 |
| FR-10 排序與回抽 | `src/LayerSmith.Core/Planning/PrintPlanner.cs`、`src/LayerSmith.Core/Planning/PathOrderer.cs` | `tests/LayerSmith.Tests/Planning/PlanningTests.cs` |
| FR-11 輸出、估時 | `src/LayerSmith.Core/Gcode/GcodeWriter.cs`、`src/LayerSmith.Core/Timing/TimeEstimator.cs` | `tests/LayerSmith.Tests/Gcode/GcodeTests.cs` |
| FR-12 回讀 | `src/LayerSmith.Core/Gcode/GcodeReader.cs` | 同上 |
| FR-13 檢視 | `src/LayerSmith.App/Views/SceneView.cs`、`src/LayerSmith.App/Rendering/LayerRenderer.cs` | `tests/LayerSmith.App.Tests/RenderingTests.cs` |
| FR-14 設定檔 | `src/LayerSmith.Core/Settings/ProfileStore.cs` | `tests/LayerSmith.Tests/Jobs/SliceJobTests.cs` 內的 `ProfileStoreTests` |
| FR-15 背景工作 | `src/LayerSmith.Core/Jobs/SliceJob.cs`、`src/LayerSmith.Presenters/SlicePresenter.cs` | `tests/LayerSmith.Tests/Jobs/SliceJobTests.cs` |
| FR-16 命令列 | `src/LayerSmith.App/Program.cs` | `tests/LayerSmith.App.Tests/MainFormTests.cs` |
