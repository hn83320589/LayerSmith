# 12 延伸練習與自我檢核

先試著自己回答，再展開答案。

## 1. 理解檢核

1. 為什麼預覽、估時與 G-code 輸出不各自從路徑計算，而要先產生 `PrintPlan`？

   <details><summary>答案</summary>

   三者讀同一份已量化、已排序的資料，就不可能互相不一致。副產品是回讀 G-code 後可以直接用同一套預覽。見 [03 章](03-architecture.md) 第 2 節、`src/LayerSmith.Core/Planning/PrintPlan.cs`。
   </details>

2. 切平面恰好通過一個頂點時，`Slicer` 怎麼避免輪廓斷開？

   <details><summary>答案</summary>

   頂點高度大於等於平面一律視為上方，沒有「在平面上」的選項。每個三角形因此只有「沒有交線」或「恰好一進一出」兩種情形。見 [08 章](08-algorithms.md) 第 3 節。
   </details>

3. `samples/cube.gcode` 第 0 層外牆四邊等長，為什麼最後一段的 E 比其他三段多 0.00001？

   <details><summary>答案</summary>

   每段輸出的是「目標累計減已輸出累計」，捨入餘數會帶到下一段，累積到半個單位時就多出一格。見 [08 章](08-algorithms.md) 第 7 節、`ExtrusionCounter.Advance()`。
   </details>

4. 背景切片期間使用者移動了模型，為什麼不需要鎖也不會讀到一半新、一半舊的資料？

   <details><summary>答案</summary>

   切片開始前已把輸入複製成 `SliceRequest`，而 `ModelEntry` 不可變，移動模型是換一個新物件。完成後再以 `Revision` 判斷結果是否過期。見 [07 章](07-code-walkthrough.md) 第 3 節。
   </details>

5. `ProgressTracker` 為什麼要在鎖裡面回報，而不是用 `Interlocked` 計數就好？

   <details><summary>答案</summary>

   計數本身可以不用鎖，但「計數後回報」是兩個動作。在鎖外回報時，兩個執行緒可能以相反順序送出，進度條會倒退。見 `src/LayerSmith.Core/Jobs/ProgressTracker.cs`。
   </details>

6. 暫存檔為什麼要和正式檔放在同一個資料夾，而不是系統的暫存資料夾？

   <details><summary>答案</summary>

   同一個磁碟區內更名是單一動作；跨磁碟的移動其實是複製加刪除，中途失敗就會留下不完整的檔案。見 [06 章](06-api-dataflow.md) 第 6 節。
   </details>

7. 為什麼參考實作要獨立成一個不引用任何專案的專案，而不是放在測試專案的一個資料夾？

   <details><summary>答案</summary>

   放在測試專案裡，隨時可能「順手」呼叫正式程式碼，兩邊就會一起錯。獨立專案讓編譯器負責擋住。見 [09 章](09-testing.md) 第 3 節。
   </details>

8. 「單層懸空小於 1 mm² 就忽略」看起來合理，問題在哪裡？

   <details><summary>答案</summary>

   單層面積與層高成正比，同一個斜面換個層高就會得到不同結論。門檻應該套用在與解析度無關的量上，例如整塊相連範圍的合計。見 [11 章](11-tradeoffs-pitfalls.md) 坑 3。
   </details>

## 2. 動手練習

### 練習 A（入門）：新增一種填充角度設定

目前填充固定為 45° 與 135° 交替。讓使用者可以設定起始角度。

- 要改的檔案：`src/LayerSmith.Core/Settings/PrintSettings.cs`（欄位與範圍）、`src/LayerSmith.Core/Toolpaths/ToolpathGenerator.cs`（`GenerateLayer()` 的 `angle`）、`src/LayerSmith.Presenters/SettingFields.cs`（畫面欄位）。
- 先寫測試：角度為 0 時，第 0 層的填充線應平行 X 軸。
- 想一想：舊的設定檔沒有這個欄位，讀取時會怎樣？需要升版嗎？

### 練習 B（中等）：讓匯入可以取消

`MeshRepairer.Repair()` 已經支援 `CancellationToken`，但 `ModelPresenter.ImportAsync()` 沒有傳入。

- 提示：參考 `SlicePresenter.RunAsync()` 處理取消的寫法；`IModelView` 需要新的事件。
- 先寫測試：匯入多個檔案途中取消，已完成的模型保留，未完成的不加入，也不跳出錯誤訊息。
- 想一想：`ModelImporter.Load()` 一次讀完整個檔案，取消要等多久才會生效？

### 練習 C（中等）：重用實心層的交集

`ToolpathGenerator.CoveredArea()` 每層重新計算上下各 4 層的交集。改成重用相鄰層的結果。

- 提示：交集不能「扣掉」離開視窗的那一層，因此不能直接用一般的滑動視窗。查詢「以兩個堆疊實作佇列」的技巧，或以固定長度分塊，預先算好前綴與後綴交集。
- 先量測再動手：`dotnet run -c Release --project tools/LayerSmith.Samples -- benchmark`。
- 驗收：所有測試通過，而且 `samples/cube.gcode` 重新產生後逐位元組相同。

### 練習 D（進階）：加入裙邊

在第一層外圍加上幾圈與模型不相連的線，解決第一段外牆缺料的問題。這目前屬於「範圍外」，很適合當作完整的小功能練習。

- 提示：第 0 層輪廓外擴後取 `Rings`；需要新的 `PathKind`，請沿著編譯錯誤與 `switch` 找出所有要處理的地方（速度、註解名稱、顏色、顯示名稱）。
- 想一想：裙邊應該最先印，`PathOrderer` 要怎麼表達？支撐在第 0 層時，裙邊要不要把它也圍進去？超出列印範圍時怎麼辦？

## 3. 延伸學習

| 主題 | 搜尋關鍵字 |
|---|---|
| 半邊資料結構 | half-edge data structure, doubly connected edge list |
| 退化情形的系統化處理 | simulation of simplicity, symbolic perturbation |
| 多邊形布林與偏移 | Vatti clipping algorithm, polygon offsetting, straight skeleton |
| 破洞填補 | minimum area triangulation, hole filling mesh Liepa |
| 內外判斷 | generalized winding number |
| 空間加速結構 | bounding volume hierarchy, surface area heuristic |
| 速度規劃 | trapezoidal motion planning, look-ahead, junction deviation |
| 性質測試 | property-based testing, metamorphic testing, test oracle problem |
| 變寬外牆 | Arachne, variable line width toolpath |
| 原子寫檔 | atomic file replace, write-ahead, crash consistency |
