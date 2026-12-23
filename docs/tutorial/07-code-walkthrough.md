# 07 程式內容導讀

這一章帶你實際讀一遍程式碼。演算法的細節放在 [08 章](08-algorithms.md)，這裡著重「資料怎麼流、為什麼這樣寫、可以學什麼」。

## 1. 建議的閱讀順序

| 順序 | 檔案 | 為什麼先讀它 |
|---|---|---|
| 1 | `src/LayerSmith.Core/Jobs/SliceJob.cs` | 整條管線濃縮在一個方法裡，讀完就有地圖 |
| 2 | `src/LayerSmith.Core/Planning/PrintPlan.cs` | 管線的終點，也是預覽、估時、輸出的共同起點 |
| 3 | `src/LayerSmith.Core/Repair/RepairReport.cs` | 看核心價值「說明問題」如何變成資料結構 |
| 4 | `src/LayerSmith.Core/Slicing/Slicer.cs` | 最能代表本專案風格的演算法：一條規則解決所有特例 |
| 5 | `src/LayerSmith.Presenters/Workspace.cs` | 畫面端的共用狀態 |
| 6 | `src/LayerSmith.Presenters/SlicePresenter.cs` | 背景工作的完整處理 |
| 7 | `src/LayerSmith.App/Program.cs` | 最後看物件怎麼組起來 |

先讀終點與資料結構，再讀演算法；反過來從畫面開始讀，很快就會迷失在控制項裡。

## 2. 程式啟動時做了什麼

```csharp
// src/LayerSmith.App/Program.cs
Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
Application.ThreadException += (_, e) =>
    MessageBox.Show($"程式發生未預期的錯誤，剛才的操作可能沒有完成。\n\n{e.Exception}", "切片工坊", /* ... */);
Application.Run(CreateMainForm(ProfileStore.CreateDefault(), args));
```

`Main` 只做三件事：設定最外層的錯誤處理、決定設定檔放哪裡、組出主視窗。真正的組合在 `CreateMainForm()`：

```csharp
// src/LayerSmith.App/Program.cs
var form = new MainForm();
var dialog = new SettingsDialog(form);
var workspace = new Workspace();
SettingsPresenter? settings = null;
var main = new MainPresenter(form, form, store, workspace, () => settings!.Open());
settings = new SettingsPresenter(dialog, form, store, workspace);
var models = new ModelPresenter(form.ModelPanel, form.Scene, form, workspace);
// ...
var slice = new SlicePresenter(form.SlicePanel, form, form, workspace, preview.GoToLayer);
```

值得學的地方：

- **`CreateMainForm()` 接受 `IProfileStore` 參數**，而不是在裡面自己建立。`MainFormTests` 因此能以記憶體版設定檔開啟真正的視窗，不會動到使用者的設定。
- **Presenter 之間只傳一個委派**（`preview.GoToLayer`），而不是整個 Presenter。相依範圍小到一個動作。
- 同一個 `form` 依序當作 `IMainView`、`IDialogs`、`IUiDispatcher` 傳入，每個 Presenter 只看得到自己需要的那一面。

關閉視窗的處理也在這裡：若切片還沒收尾，先取消關閉、要求停止、等 `slice.Running` 完成，再真正關閉。省掉這段，暫存檔就可能留在使用者的資料夾。

## 3. 走讀：按下「切片」之後

這是最能代表整個系統的流程，共六站。

### 第 1 站：拍快照

```csharp
// src/LayerSmith.Presenters/SlicePresenter.cs
int revision = _workspace.Revision;                       // ①
var models = _workspace.Models;
var request = new SliceRequest(                           // ②
    [.. models.Select(m => m.Placed)], _workspace.Library.Settings,
    _workspace.Library.CurrentPrinter, _workspace.Library.CurrentMaterial);
```

① `Revision` 是一個只會遞增的整數，模型或設定每變一次就加一。等背景工作回來時再比對，就知道結果是否過期。它比「比較前後內容是否相同」便宜得多，也不會漏。

② 進入背景前，把所有輸入複製成不可變的 `SliceRequest`。背景執行緒從此不再碰 `Workspace`，所以 `Workspace` 完全不需要鎖。

### 第 2 站：統一的背景執行外殼

```csharp
// src/LayerSmith.Presenters/SlicePresenter.cs
try
{
    return await Task.Run(() => work(progress, cancellation.Token));
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    (status, fraction) = ($"已取消{action}。", 0);
    return null;
}
catch (Exception ex) when (ErrorText.IsExpected(ex))
{
    (status, fraction) = ($"{action}失敗。", 0);
    _dialogs.ShowError($"{action}失敗：{ErrorText.Describe(ex)}");
    return null;
}
finally
{
    _running = null;
    finished.SetResult();
    _view.ShowProgress(fraction, status);
    ShowState();
}
```

切片與匯出共用 `RunAsync<T>()`，差別只在傳入的 `work`。注意三件事：

- 取消的 `catch` 有條件：只有「真的是我們要求取消」才當作取消。
- 沒有 `catch (Exception)` 全包。未預期的錯誤會穿過去，到最外層顯示。
- 狀態復原放在 `finally`，不管走哪條路，按鈕都會恢復。

### 第 3 站：管線本體

```csharp
// src/LayerSmith.Core/Jobs/SliceJob.cs
progress.BeginStage("切層", 0.2 * share, layers.Length);
var slices = Slicer.Slice(request.Models, layers, options, progress.Step);

progress.BeginStage("產生路徑", 0.6 * share, layers.Length);
var toolpaths = ToolpathGenerator.Generate(slices, request.Settings, options, progress.Step);

progress.BeginStage("安排列印順序", 0.15 * share, 1);
var plan = PrintPlanner.Create(layers, toolpaths, request.Settings, request.Printer, request.Material, options: options);
progress.Step();
```

每個階段是一個靜態方法：吃進前一站的陣列，吐出新的陣列。進度只以 `Action`（`progress.Step`）傳入，演算法不需要知道「進度條」這個概念。

`Validate()` 在最前面就先展開一次起始與結束 G-code 的代換名稱。若使用者打錯名稱，立刻就會知道，不必等切完、匯出時才失敗。這是 fail fast 的具體做法。

### 第 4 站：平行但結果固定

```csharp
// src/LayerSmith.Core/Slicing/Slicer.cs
var results = new SliceResult[layers.Length];
Parallel.For(0, layers.Length, options ?? new ParallelOptions(), i =>
{
    // ... 只讀取共用資料，計算第 i 層
    results[i] = Merge(parts);
    layerDone?.Invoke();
});
```

先配置好固定長度的陣列，每個執行緒只寫自己的那一格。沒有鎖、沒有 `ConcurrentBag`，結果的順序也與執行緒排程無關。「相同輸入逐位元組相同」這個需求，靠的就是這個簡單的寫法，並由 `Output_IsIdenticalForAnyThreadCount` 驗證。

排序階段則**刻意不平行**：每一層的起點取決於前一層的終點，本質上是循序的。

### 第 5 站：進度

```csharp
// src/LayerSmith.Core/Jobs/ProgressTracker.cs
public void Step()
{
    lock (_lock)
    {
        _done++;
        Report(_start + _weight * Math.Min(1, (double)_done / _total));
    }
}
```

計數與回報在**同一個鎖**內。若只用 `Interlocked.Increment` 計數、在鎖外回報，兩個執行緒可能以相反順序送出 51% 與 50%，進度條就會倒退。

### 第 6 站：回到畫面

`DispatchedProgress` 透過 `IUiDispatcher.Post()` 把回報切回畫面執行緒。完成後比對 `Revision`，相符才 `SetPreview()`；`Workspace` 發出 `PreviewChanged`，預覽、主視窗、切片面板各自更新，彼此不認識。

## 4. 核心模組

### 4.1 Import

- **職責**：把檔案變成 `Mesh`，單位統一為公釐。
- **關鍵**：`ModelImporter.Load()`、`StlReader.Read()`、`ObjReader.Read()`。
- **值得學**：座標上限 100,000 mm 在讀取時就檢查。後面的 2D 運算把公釐乘上 10⁶ 轉成整數，沒有上限的話，損毀的檔案會造成溢位，而且錯誤會出現在很遠的地方。
- **可改進**：整個檔案一次讀進記憶體（`File.ReadAllBytes`）；`MeshRepairer.Repair()` 支援取消，但 `ModelPresenter` 沒有傳入權杖，匯入大型模型時無法中途取消。

### 4.2 Repair

- **職責**：檢查、修復，並留下完整紀錄。
- **關鍵**：`MeshRepairer.Repair()` 是流程，其餘每個類別負責一件事：`VertexWelder`、`DegenerateRemover`、`EdgeTable`、`ShellBuilder`、`HoleFiller`、`SeamFinder`、`ShellVolume`、`ShellNesting`。
- **值得學**：用整數編號表示半邊（half-edge）。編號 = 三角形 × 3 + 邊序，於是「屬於哪個面」是除以 3，「下一條邊」是加一，完全不需要物件。

```csharp
// src/LayerSmith.Core/Repair/EdgeTable.cs
public static int Next(int halfEdge) => halfEdge % 3 == 2 ? halfEdge - 2 : halfEdge + 1;
```

  配對也不用雜湊表：把每條邊的兩個端點壓成一個 `ulong` 後排序，相同的邊自然相鄰。相鄰 1 個是破洞、2 個是正常、3 個以上是非流形。50 萬面的模型有 150 萬個半邊，陣列排序比建立大量小物件友善得多。

- **可改進**：`MeshRepairer.cs` 約 290 行，補洞與方向判斷兩段各有不少分支，可以再拆成獨立類別。

### 4.3 Slicing

- **職責**：分層、求交線、串成封閉輪廓。
- **關鍵**：`LayerSchedule.Create()`、`Slicer.Slice()`、`ContourChainer.Chain()`。
- **值得學**：線段的端點以**網格邊編號**識別，不比對座標，因此沒有「多近算同一點」的容差問題。詳見 [08 章](08-algorithms.md) 第 3 節。
- **可改進**：`ContourChainer.JoinOpenChains()` 兩兩比較所有開口，開口很多時是平方時間。

### 4.4 Toolpaths

- **職責**：由輪廓產生外牆、實心、填充、支撐，並找出印不出來的部分。
- **關鍵**：`ToolpathGenerator.Generate()`、`LineFiller.Fill()`、`SupportGenerator.Generate()`。
- **值得學**：區域運算寫起來就像數學式。

```csharp
// src/LayerSmith.Core/Toolpaths/ToolpathGenerator.cs
var fill = island.Offset(-(settings.WallCount - FillOverlap) * width);
var solid = covered is null ? Region.Empty : fill.Subtract(covered);
var sparse = covered is null ? fill : fill.Intersect(covered);
```

  `covered` 是上下各幾層輪廓的交集，也就是「上下都有東西蓋住」的部分。填充區域扣掉它就是要做成實心的地方，與它相交的就是內部。`Region` 封裝 Clipper2 之後，這段程式碼幾乎不需要註解。

- **可改進**：`CoveredArea()` 每層都重新計算最多 8 次交集，相鄰層之間有很多重複。📄 `docs/02-開發計畫.md` 第 6 節已把「滑動視窗重用交集」列為備案，因為效能達標而沒有做。

### 4.5 Planning

- **職責**：量化座標、決定順序、接縫、回抽，凍結成 `PrintPlan`。
- **關鍵**：`PrintPlanner.Create()`、`PathOrderer.Order()`、`MotionSequence.Expand()`。
- **值得學**：最近鄰排序是貪婪法，偶爾會比原順序更差。程式不試圖證明它更好，而是**算出兩者的總長，差就退回**：

```csharp
// src/LayerSmith.Core/Planning/PrintPlanner.cs
if (TotalTravel(ordered) > TotalTravel(generated))
{
    ordered = generated; // 最近鄰偶爾會更差；保證不比產生順序長。
}
```

  兩行就把「通常比較好」變成「保證不會更差」，也讓驗收標準 14 可以直接測試。

- **值得學**：`MotionSequence.Expand()` 把計畫展開成動作，`GcodeWriter` 與 `TimeEstimator` 都讀它。估時因此不會漏算回抽，也不會與輸出的內容不同。
- **可改進**：最近鄰每次都掃過剩下的所有路徑，一層有 n 條路徑時是 n² 次比較。

### 4.6 Gcode

- **職責**：輸出與回讀。
- **值得學**：`GcodeWriter` 的 `LineBuffer.Fixed()` 以整數組出小數文字，不經過浮點數格式化。好處有三個：不會有地區設定的逗號小數點、不會有捨入歧義、速度快。
- **可改進**：版本字串 `LayerSmith 1.0` 寫死在 `GcodeWriter.cs`，與 `Directory.Build.props` 的版本號各自維護。

### 4.7 Settings

- **職責**：設定值、合理範圍、JSON 存取。
- **值得學**：`Check.Range()` 寫成 `!(value >= min && value <= max)`，而不是 `value < min || value > max`。遇到 `NaN` 時前者會報錯，後者會放行。
- **值得學**：設定檔損毀時先備份成 `profiles.invalid-1` 之類的新檔名再改用預設值，避免下次儲存時蓋掉還能救回的內容。

### 4.8 Presenters 與 App

- **職責**：流程與畫面。
- **關鍵**：`Workspace` 保存狀態；每個 Presenter 訂閱事件並更新自己的 View。
- **值得學**：`ModelEntry` 移動時產生新物件，但**搜尋樹共用**。樹建在模型原始座標上，點選時把射線反向轉回原始座標，移動模型就不必重建：

```csharp
// src/LayerSmith.Presenters/Workspace.cs
var localDirection = Transform.Rotation.Undo(direction) * (1 / Transform.Scale); // 不正規化，距離才能跨模型比較。
return _tree.Value.Raycast(Transform.ToLocal(origin), localDirection) is { } hit
    ? (hit.Distance, Transform.Rotation.Apply(Source.Mesh.NormalOf(hit.Triangle)))
    : null;
```

- **值得學**：`PlacementPresenter.CheckPlacement()` 是 `async void`，乍看違反慣例，卻是刻意的。它是最外層的事件處理，若改成丟棄 `Task`，未預期的例外就會無聲消失；`async void` 則會把例外送回畫面執行緒顯示。過程見 [11 章](11-tradeoffs-pitfalls.md)。
- **可改進**：3D 畫面的內容沒有自動測試，只有幾何計算在 Core 測過。
