# 09 測試

切片工具最難測的地方是：**大多數輸入沒有現成的正確答案**。一顆隨機的石頭切在 7.3 mm 高，截面積應該是多少？這一章說明專案怎麼處理這個問題。

## 1. 策略與層級

| 層級 | 測什麼 | 位置 |
|---|---|---|
| 架構測試 | Core 與 Presenters 沒有引用 UI；參考實作沒有引用專案程式 | `tests/LayerSmith.Tests/Foundation/FoundationTests.cs` |
| 單元測試 | 手算得出答案的例子，例如 20 mm 方塊恰為 99 層 | `tests/LayerSmith.Tests/` 各資料夾 |
| 性質測試 | 對隨機輸入都該成立的規則 | 同上，使用 `Property.Check()` |
| 參考實作比對 | 用完全不同的算法再算一次 | `tests/LayerSmith.Reference/` |
| 範例核對 | 範例模型的層數、體積、警告 | `tests/LayerSmith.Tests/Jobs/SampleTests.cs` |
| Presenter 測試 | 以假的畫面走完流程 | `tests/LayerSmith.Tests/Presenters/PresenterTests.cs` |
| 視窗測試 | 開啟真正的主視窗匯入、切片、關閉；2D 繪製的顏色 | `tests/LayerSmith.App.Tests/` |
| 效能測試 | 20 秒、1.5 GB、50 ms | 標記 `Category=Performance` |

共 410 個測試案例、24 組性質測試。

> 📄 依據：`docs/03-測試報告.md` 第 1 節

## 2. 執行方式

```powershell
dotnet test -c Release                                                  # 全部
dotnet test -c Release --filter-not-trait "Category=Performance"        # 排除效能測試
dotnet test -c Release --filter-trait "Category=Performance"            # 只跑效能測試
```

性質測試失敗時，訊息會附上種子。設定環境變數後重跑同一個測試，就只執行那個案例：

```powershell
$env:LAYERSMITH_SEED = "<訊息中的種子>"
dotnet test -c Release
Remove-Item Env:LAYERSMITH_SEED     # 用完要清掉，否則其他性質測試也只會跑一個案例
```

## 3. 三個值得學的做法

### 3.1 獨立參考實作

正式程式切層要建邊表、串輪廓、做多邊形聯集；參考實作 `ReferenceGeometry.SectionArea()` 只用格林定理，把每個三角形的貢獻直接相加，連輪廓都不需要。兩者若有相同的錯誤，只能是巧合。

`tests/LayerSmith.Reference` 不引用任何專案，只收陣列與字串。這不是口頭約定：專案檔裡沒有任何參考，編譯器就不會讓人偷用正式程式碼。

### 3.2 性質比範例更能抓到錯

| 性質 | 測試 |
|---|---|
| 隨機翻轉一些面後修復，體積要還原 | `FlippedTriangles_*` |
| 切面通過任意頂點時，面積等於上極限或下極限 | `PlaneThroughVertices_EqualsOneOfTheLimits` |
| 排序後每條路徑恰好一次，空移不變長 | `EveryPathIsPrintedOnce_AndTravelNeverGrows` |
| 寫出再讀回，每個座標相同 | `RoundTrip_RestoresEveryPath` |

寫性質的訣竅是找「不變量」「來回一致」「兩種算法相同」「不會變差」。

### 3.3 預期值不由程式回填

範例的預期值寫在 `tools/LayerSmith.Samples/SampleCatalog.cs`，來自手算、解析公式或參考實作。若直接把程式輸出存成預期值，測試只能證明「結果沒變」，不能證明「結果是對的」。

> 📄 依據：commit `f15a1e3`「範例的預期值以手算、解析公式或參考實作取得，不由程式輸出回填」

## 4. 走讀一：任何時間點取消都不留檔案

需求是「任意時間取消」。只測「開始後 100 毫秒取消」既不穩定，也測不到關鍵時刻。

```csharp
// tests/LayerSmith.Tests/Jobs/SliceJobTests.cs
var full = new ProgressRecorder();
SliceJob.RunAndExport(request, path, full);              // ① 先完整跑一次
Assert.True(full.Reports.Count > 80);

File.WriteAllText(path, "舊檔內容");                      // ② 放一個同名舊檔
for (int stopAt = 1; stopAt < full.Reports.Count; stopAt++)
{
    using var source = new CancellationTokenSource();
    var progress = new ProgressRecorder(count =>
    {
        if (count == stopAt)
        {
            source.Cancel();                             // ③ 在第 stopAt 次回報時取消
        }
    });
    Assert.ThrowsAny<OperationCanceledException>(() => SliceJob.RunAndExport(request, path, progress, source.Token));
    Assert.Equal([path], Directory.GetFiles(Folder));    // ④ 資料夾裡只有舊檔
    Assert.Equal("舊檔內容", File.ReadAllText(path));
}
```

① 用完整執行得知共有幾個進度點，③ 再對**每一個**點各跑一次。進度回報是同步的，所以取消必定發生在該時刻，不靠計時器，也不會時好時壞。④ 同時驗證沒有殘留暫存檔，舊檔也沒有被動到。

可以帶走的技巧：**把時間軸換成事件軸**。凡是「任意時間點」的需求，都先找出離散的觀察點，再逐點測試。

## 5. 走讀二：與參考實作比對截面積

```csharp
// tests/LayerSmith.Tests/Slicing/SlicingTests.cs
public void SectionArea_MatchesReference() => Property.Check(501, 300, random =>
{
    var mesh = random.Next(4) == 0 ? RandomShapes.BlobWithCavity(random) : RandomShapes.Solid(random);
    double z = random.Range(0.02, 0.98) * mesh.ComputeBounds().Max.Z;
    double expected = ReferenceGeometry.SectionArea(mesh.ToSoup(), z);
    var result = Slicer.SliceAt(MeshRepairer.Repair(mesh), z);
    Assert.Empty(result.OpenGaps);
    MeshExtensions.AssertRelative(expected, result.Region.AreaMm2, 1e-6);
});
```

四分之一的案例刻意帶空腔，讓較難的情形有足夠比例。`501` 是固定種子，所以每次執行的 300 個案例都相同，CI 不會隨機變紅；想找新的反例時，改種子或加大次數即可。

## 6. Presenter 怎麼測

`tests/LayerSmith.Tests/Presenters/Fakes.cs` 的 `Harness` 用假的畫面、對話框與設定檔組出六個 Presenter，形狀和 `Program.CreateMainForm()` 幾乎一樣。`ImmediateDispatcher` 把「切回畫面執行緒」換成直接執行，測試因此是同步而穩定的。

## 7. 覆蓋範圍與缺口

| 已涵蓋 | 沒有涵蓋 |
|---|---|
| Core 所有模組、全部驗收標準 | 沒有量測程式碼覆蓋率 |
| 六個 Presenter 的流程 | 3D 畫面實際畫出的內容 |
| 主視窗從匯入到切片、切片中關閉 | 以實體滑鼠拖曳旋轉與平移 |
| 2D 繪製的顏色、縮放、換層速度 | 高 DPI、多螢幕 |
| 與 PrusaSlicer 檢視器的相容性（人工） | 實體印表機試印 |

> 📄 依據：`docs/03-測試報告.md` 第 4、5 節；第一列的「沒有量測」由專案檔與 CI 設定確認

## 8. 建議補強（建議，尚未實作）

1. **匯入大型模型時的取消**：目前沒有取消途徑，應先加功能再測。
2. **G-code 讀取器的模糊測試**：對範例檔隨機刪改字元，確認只會得到 `GcodeFormatException` 或正常結果，不會出現其他例外。
3. **多開口的切層效能**：`ContourChainer.JoinOpenChains()` 是平方時間，可加入上千個開口的案例。
4. **設定檔版本升級**：目前只有版本 1，未來新增版本 2 時要先寫讀取舊檔的測試。
