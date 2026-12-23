# 切片工坊 LayerSmith

[![CI](https://github.com/hn83320589/LayerSmith/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/hn83320589/LayerSmith/actions/workflows/ci.yml?query=branch%3Amain)

給社區自造空間志工使用的離線 3D 列印切片工具：**先說明模型有什麼問題，再產生列印檔**。

Windows 桌面程式（.NET 10、WinForms），完全離線，不需安裝資料庫或其他服務。

| 1　匯入檢查：標示無法修復的破洞 | 2　擺放 |
|---|---|
| ![匯入檢查](docs/images/1-import.png) | ![擺放](docs/images/2-place.png) |

**3　切片與預覽**：依路徑種類著色，可拖曳層數與層內進度

![切片與預覽](docs/images/3-preview.png)

**輸出的 G-code 在 PrusaSlicer 2.9.8 檢視器中開啟**：124 層與路徑種類都正確辨識，綠色為支撐（[`samples/t-cantilever.gcode`](samples/t-cantilever.gcode)）

![在 PrusaSlicer 中開啟](docs/images/4-prusaslicer.png)

## 使用方式

1. 到 [Actions](https://github.com/hn83320589/LayerSmith/actions/workflows/ci.yml?query=branch%3Amain) 開啟最新一次執行，下載 `LayerSmith-win-x64`，解壓後執行 `LayerSmith.exe`。已包含 .NET，不必另外安裝。
2. **匯入檢查**：選擇單位後匯入 STL 或 OBJ。左側逐項列出修了什麼、哪些修不了；點選項目，畫面會移到該處並標紅。
3. **擺放**：移動、旋轉、等比縮放，或點選一個面貼平底板。超出列印範圍或模型重疊時會警告。
4. **切片與預覽**：切片後檢查每一層，再匯出 G-code。有警告時會先請您確認；輪廓無法封閉時禁止匯出。

也可以把檔案路徑當作參數啟動，例如 `LayerSmith.exe model.stl`。印表機、材料與列印設定存於 `%LocalAppData%\LayerSmith\profiles.json`。

> 第一次使用某台印表機前，請先在「設定 → 印表機」核對列印範圍與起始 G-code，並在旁監看首次列印。

## 從原始碼建置

需要 Windows 與 .NET 10 SDK。

```powershell
dotnet build -c Release
dotnet test -c Release                                             # 全部測試，含效能測試
dotnet run --project src/LayerSmith.App
dotnet run -c Release --project tools/LayerSmith.Samples -- generate samples --large   # 重新產生範例
dotnet run -c Release --project tools/LayerSmith.Samples -- benchmark                  # 效能量測
```

## 架構

```
檔案 → Import → Repair → Placement → Slicing → Toolpaths → Planning → PrintPlan
                                                                        ├→ GcodeWriter →（檔案）→ GcodeReader
                                                                        ├→ TimeEstimator
                                                                        └→ 2D 預覽
```

| 專案 | 內容 | 相依 |
|---|---|---|
| `src/LayerSmith.Core` | 讀取、修復、切層、路徑、排序、G-code、估時 | Clipper2 |
| `src/LayerSmith.Presenters` | 流程與狀態，不含任何畫面程式 | Core |
| `src/LayerSmith.App` | WinForms 畫面、OpenGL 3D 檢視、GDI+ 2D 預覽 | Presenters、OpenTK.GLControl |
| `tools/LayerSmith.Samples` | 模型產生器、效能量測 | Core |
| `tests/LayerSmith.Reference` | 獨立參考實作：截面積、體積、G-code 解譯器 | 無 |

- 每個階段都是純函式，逐層平行，結果寫入預先配置的位置，因此輸出與執行緒數無關。
- 預覽、估時與輸出讀取同一份不可變的 `PrintPlan`，三者必定一致。
- Core 與 Presenters 不引用任何 UI 組件，由測試檢查。
- 只有多邊形的布林與偏移使用 Clipper2，並封裝在 `Region`；其餘演算法皆自行實作。

設計決定與理由見 [系統分析與架構](docs/01-系統分析與架構.md)，驗收結果見 [測試報告](docs/03-測試報告.md)。想從頭理解程式或學習其中的演算法，請由[教學文件](docs/tutorial/00-index.md)開始。

## 演算法

### 修復

1. 以空間雜湊合併 0.001 mm 內的頂點。
2. 移除退化三角形。三點共線者先分割相鄰的面再移除，不會留下破洞。
3. 建立邊表：1 個面的邊是破洞，3 個以上是非流形邊（只回報，不修改）。
4. 走訪相鄰的面統一方向；無法一致者（如莫比烏斯帶）列為無法修復。
5. 100 條邊以內的破洞，以最小面積動態規劃補面，非平面破洞也適用。兩側只差 0.1 mm 以內的未縫合接縫不補，留給切層時接合。
6. 判斷殼的巢狀深度：偶數層是實體、奇數層是空腔，並據此調整內外方向。仍有破洞的殼，先把邊界虛擬封到中心再判斷。

### 切層

- 平面在每層的中間高度。頂點高度大於等於平面視為上方，其餘為下方；只用這一條規則，恰好通過頂點、邊或水平面時輪廓仍然封閉。
- 交點依網格邊編號串接，不比對座標，沒有容差問題。0.1 mm 以內的開口自動接合，更大的列為錯誤。
- 各殼輪廓保留方向後以 Positive 規則合併，孔洞、空腔、島嶼與重疊一次處理。

### 路徑

- **外牆**：第 k 圈由原始輪廓偏移 (k + 0.5) × 線寬，不逐圈累加誤差。
- **實心層**：填充區域減去上下各 4 層（可設定）輪廓的交集。
- **填充**：45° 與 135° 逐層交替的掃描線，以底板原點對齊，各層自然疊合。
- **支撐**：由上往下累積懸空區域，隔一層開始，並與模型保持 0.8 mm。太小的懸空處不加支撐，但會列出。
- **薄壁**：開運算後消失的部分，列出層號與面積，並在預覽中標示。
- **排序**：逐座島嶼列印，先外牆再填充，以最近鄰縮短空移；若比原順序長就採用原順序。
- **回抽**：空移超過 1.5 mm 且穿越輪廓時才回抽。
- **擠出量**：每段的捨入餘數帶到下一段，長時間列印也不會累積誤差。

## 效能

50 萬個三角形、500 層，由讀取 STL 到寫出 37 MB 的 G-code：

| 項目 | 實測 | 要求 |
|---|---|---|
| 匯入到輸出 | 3.3–3.6 秒（三次） | ≤ 20 秒 |
| 記憶體峰值 | 314 MB | ≤ 1.5 GB |
| 切換預覽層 | 最慢 9.4 ms，中位數 4–7 ms | ≤ 50 ms |

環境：Intel Core i7-13700（16 核 24 緒）、32 GB RAM、Intel UHD 770、Windows 11 Pro、.NET 10.0。前兩項為 Release 建置；記憶體為命令列量測，不含視窗。CI 每次也會量測並上傳數據，但共用 runner 速度不穩定，只供參考。

## 範例

[`samples/`](samples) 有 14 個模型與兩份 G-code（20 mm 方塊、含支撐的 T 形懸臂），[`expected.json`](samples/expected.json) 記載每個模型的層數、體積、指定層面積、修復項目與警告。預期值來自手算、解析公式或參考實作，並由測試逐一核對。50 萬面模型約 25 MB，不放入 git，可用上述指令產生，或下載 CI 的 `LayerSmith-samples`。

## 取捨

- **整份計畫留在記憶體**，不逐層串流。實心層需要前後各 4 層、支撐需要由上往下計算，串流會複雜許多，而記憶體用量遠低於上限。
- **有錯就禁止輸出**。輪廓無法封閉時不猜測形狀，請使用者先修補模型。
- **不自動修改非流形邊**。無法判斷哪一側是實體，猜錯會改變模型。
- **斜面支撐比公式多**。「本層輪廓減去下一層外擴」在斜面上只得到一條條細帶，60° 時只涵蓋 42%，印出來是懸空的點線。因此把細帶之間補滿，代價是多用一些支撐材料。
- **以相連範圍的合計面積判斷懸空是否太小**，而非單層面積；否則層高調小時，同一個斜面的支撐會整片消失。
- **Clipper2 的 C# 版已停止維護**，因此鎖定版本並集中封裝，日後可單獨替換。

## 已知限制

- 不支援橋接、裙邊、可變層高、變寬外牆、弧線指令（G2/G3）、多擠出頭與直接連線印表機。
- 窄於線寬的薄壁不會印出，只會警告。
- 小於 60° 的尖角，尖端會被截平並列為警告。
- 兩個互相重疊的空腔，其交集內若又有獨立實體，該實體會消失；偵測到時會警告。
- 估計時間不含加熱，也不模擬韌體的 jerk 或 junction deviation，與實際會有差距。
- 3D 檢視需要 OpenGL 3.3；不支援時會顯示原因，其他功能照常。
- 懸空寬度在水平間距（0.8 mm）以內時不會有支撐，也不會另外警告。
- 未縫合的面若方向與相鄰的面相反，不會自動翻正；該層列為錯誤並禁止輸出。
- 內建的起始 G-code 沒有擠料線，也沒有裙邊，第一段外牆可能缺料。可在「設定 → 印表機」的起始 G-code 自行加入擠料線。
- 尚未在實體印表機上試印。

## 使用的套件

Clipper2 2.0.0（Boost 1.0）、OpenTK.GLControl 4.0.2（MIT）、xunit.v3 4.0.4（Apache 2.0，僅測試使用）。

## 授權

本專案採用 [MIT 授權](LICENSE)。使用的套件各依其原授權。
