# 03 架構設計

## 1. 整體架構

重點：箭頭只往下指。所有運算都在 Core，畫面只是最外層的一片殼；外部世界只有檔案，沒有網路。

```mermaid
flowchart TD
    subgraph UI["LayerSmith.App（net10.0-windows）"]
        Forms["WinForms 畫面"]
        GL["3D 檢視 (OpenTK)"]
        GDI["2D 預覽 (GDI+)"]
    end
    subgraph PR["LayerSmith.Presenters（net10.0）"]
        Pres["六個 Presenter"]
        WS["Workspace 共用狀態"]
    end
    subgraph CO["LayerSmith.Core（net10.0）"]
        Job["SliceJob 切片流程"]
        Algo["匯入、修復、切層、路徑、規劃"]
        Store["ProfileStore 設定檔"]
    end
    Clip["Clipper2"]
    Disk[("本機檔案：STL、OBJ、G-code、JSON")]
    UI --> PR
    PR --> CO
    Pres --> WS
    Job --> Algo
    Algo --> Clip
    CO --> Disk
```

## 2. 核心想法：逐層管線加單一列印計畫

重點：前半段是一條直線，後半段由同一份 `PrintPlan` 分給三個用途。

```mermaid
flowchart LR
    F["檔案"] --> I["Import"] --> R["Repair"] --> P["Placement"] --> S["Slicing"] --> T["Toolpaths"] --> L["Planning"] --> PP["PrintPlan"]
    PP --> G["GcodeWriter"]
    PP --> E["TimeEstimator"]
    PP --> V["2D 預覽"]
    G --> D["G-code 檔"] --> GR["GcodeReader"] --> PP2["PrintPlan（回讀）"]
```

**為什麼要有 `PrintPlan` 這一站？** 預覽、估時、輸出若各自從路徑算起，就會各自捨入、各自決定順序，遲早出現「畫面上有、檔案裡沒有」的差異。先把座標量化到輸出精度（0.001 mm）、把順序與回抽都決定好，再凍結成不可變物件，三者就只是同一份資料的三種呈現。

比較過的方案：

| 方案 | 優點 | 沒選的原因 |
|---|---|---|
| **A. 逐層管線＋單一計畫（採用）** | 每階段可單獨測試，結果與執行緒數無關 | 代價：全部路徑留在記憶體 |
| B. 串流，逐層算完就寫檔 | 最省記憶體 | 實心層要看上下各 4 層、支撐要由上往下算，串流會很複雜 |
| C. 先做 3D 布林合併再切層 | 切層最單純 | 3D 布林最難做穩，又不得使用現成套件 |

> 📄 依據：`docs/01-系統分析與架構.md` 第 3 節

B 的優勢在此用不到：50 萬面、500 層實測峰值 314 MB，上限是 1.5 GB。這是「先估算再決定要不要為效能付出複雜度」的例子。

## 3. 分層職責

| 層 | 負責 | 不可以做 |
|---|---|---|
| App | 畫出東西、把滑鼠與按鍵轉成事件、檔案對話框、組合物件 | 任何流程判斷 |
| Presenters | 流程、狀態、哪些按鈕可按、白話訊息的組合 | 引用 WinForms、`System.Drawing`、OpenTK |
| Core | 所有演算法、檔案格式、設定檔、背景工作的內容 | 知道畫面存在 |

「不可以做」不是靠自律：Core 與 Presenters 的目標框架是 `net10.0`（不含 `-windows`），引用 WinForms 會直接無法編譯；`ArchitectureTests` 再檢查一次組件引用。

## 4. 目錄導覽

```
src/
├── LayerSmith.Core/
│   ├── Import/       檔案 → Mesh；判斷格式、換算單位、說明損毀原因
│   ├── Geometry/     向量、網格、BVH、Region（唯一接觸 Clipper2 運算的地方）
│   ├── Repair/       檢查與修復，產生 RepairReport
│   ├── Placement/    位置與旋轉、貼平、超界與重疊檢查、自動找空位
│   ├── Slicing/      分層表、切平面、把線段串成輪廓
│   ├── Toolpaths/    外牆、實心、填充、支撐、薄壁
│   ├── Planning/     量化、排序、接縫、回抽 → PrintPlan；再展開成動作
│   ├── Gcode/        輸出與回讀
│   ├── Timing/       梯形速度估時
│   ├── Settings/     設定值、驗證、JSON 存取
│   └── Jobs/         串起整條管線：進度、取消、安全寫檔
├── LayerSmith.Presenters/   每個畫面一個 Presenter，加上 Workspace
└── LayerSmith.App/
    ├── Program.cs    進入點，也是唯一組合物件的地方
    ├── Rendering/    3D 與 2D 繪製
    └── Views/        WinForms 控制項，實作 Presenter 定義的介面
tools/LayerSmith.Samples/    範例模型產生器與效能量測
tests/
├── LayerSmith.Reference/    獨立參考實作，不引用任何專案
├── LayerSmith.Tests/        Core 與 Presenters 的測試
└── LayerSmith.App.Tests/    視窗與 2D 繪製測試
samples/                     範例模型、預期結果、兩份 G-code
docs/                        設計、計畫、測試報告與本教學
```

## 5. 模組相依關係

重點：專案之間沒有循環，而且 `LayerSmith.Reference` 刻意孤立。

```mermaid
flowchart BT
    Core["LayerSmith.Core"]
    Pres["LayerSmith.Presenters"] --> Core
    App["LayerSmith.App"] --> Pres
    App --> Core
    Samples["LayerSmith.Samples"] --> Core
    Ref["LayerSmith.Reference（無相依）"]
    Tests["LayerSmith.Tests"] --> Pres
    Tests --> Core
    Tests --> Samples
    Tests --> Ref
    AppTests["LayerSmith.App.Tests"] --> App
    AppTests --> Samples
```

專案層級由編譯器保證沒有循環。Core **內部**的命名空間則不是完全單向：`Repair` 使用 `Slicer.MaxJoinableGapMm`（`src/LayerSmith.Core/Repair/SeamFinder.cs`），而 `Slicing` 的輸入是 `RepairedModel`，兩者互相引用。

> 🔍 推斷：這是刻意共用同一個 0.1 mm 常數，讓「修復時不補的接縫」與「切層時能接合的細縫」定義一致；代價是命名空間雙向相依。若要拆開，可把常數移到兩者之外（理由：`MeshRepairer` 的訊息文字也引用同一常數）

## 6. 使用到的設計模式

| 模式 | 用在哪裡 | 為什麼用 | 不用會怎樣 |
|---|---|---|---|
| MVP（Model-View-Presenter） | `src/LayerSmith.Presenters/Views.cs` 定義介面，`src/LayerSmith.App/Views/` 實作 | 流程可脫離視窗測試 | 流程寫在事件處理常式裡，只能靠人工點 |
| Pipeline | `SliceJob.Run()` 依序呼叫各階段的靜態方法 | 每階段是純函式，可單獨測試與平行 | 階段之間共用可變狀態，平行時結果不固定 |
| 不可變物件（Immutable Object） | `PrintPlan`、`ModelEntry`、所有 `record` | 背景執行緒拿到的是快照，不需要鎖 | 切片途中使用者移動模型會讀到一半新一半舊 |
| Façade | `Region` 封裝 Clipper2 | 該套件的 C# 版已停止維護，要能單獨替換 | 換函式庫得改遍所有路徑程式 |
| Strategy（以介面替換） | `IUiDispatcher`、`IProfileStore`、`IDialogs` | 測試換成同步、記憶體、假的版本 | 測試會跳出真的對話框 |
| Observer | `Workspace` 的四個事件 | Presenter 之間不直接呼叫 | 六個 Presenter 互相持有參考 |
| Composition Root | `Program.CreateMainForm()` | 物件關係集中在一處 | 需要 DI 容器，或相依四散 |

沒有使用 DI 容器。物件圖只有十來個物件，手動 `new` 一目了然。

> 🔍 推斷：不用 DI 容器是因為規模小、需求書又限制套件（理由：文件未記載此決定，但 `CreateMainForm()` 全部手動組合）

## 7. 橫切關注點

| 關注點 | 做法 | 位置 |
|---|---|---|
| 錯誤處理 | 可預期的錯誤（`UserInputException`、`IOException`、`UnauthorizedAccessException`）轉成白話訊息；其他例外視為程式錯誤，往外拋到最外層顯示 | `src/LayerSmith.Presenters/BackgroundWork.cs`、`src/LayerSmith.App/Program.cs` |
| 設定管理 | 單一 JSON 檔，載入時驗證；損毀時備份原檔並改用預設值 | `src/LayerSmith.Core/Settings/ProfileStore.cs` |
| 平行與取消 | 每階段接受 `ParallelOptions`，內含取消權杖與執行緒上限 | `src/LayerSmith.Core/Jobs/SliceJob.cs` |
| 檔案一致性 | 先寫暫存檔，再一次更名 | `src/LayerSmith.Core/Jobs/AtomicFile.cs` |
| 地區設定 | 讀寫數字一律用 `InvariantCulture`，或直接以整數組字 | `src/LayerSmith.Core/Gcode/GcodeWriter.cs` |
| 日誌 | **沒有日誌機制**。未預期的錯誤只顯示在對話框，不寫檔 | — |
| 驗證授權 | 不適用：單機、單一使用者 | — |

錯誤處理這一列最值得帶走。`ErrorText.IsExpected()` 是一份**白名單**，搭配 `catch (Exception ex) when (...)`：只有名單內的錯誤會被接住，`NullReferenceException` 之類的程式錯誤永遠不會被包裝成「檔案存取失敗」。例外過濾器（exception filter）不成立時不會展開堆疊，除錯時看到的仍是原始現場。
