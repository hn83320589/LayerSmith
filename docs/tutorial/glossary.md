# 名詞對照表

## 3D 列印術語

| 名詞 | 說明 | 出現位置 |
|---|---|---|
| 切片（slicing） | 把立體模型切成一層層並轉成噴嘴路徑 | 全專案 |
| G-code | 印表機逐行執行的指令 | 06 章、`src/LayerSmith.Core/Gcode/` |
| Marlin | 常見的印表機韌體，本專案輸出的目標 | 06 章 |
| 層高／首層高 | 每層厚度；首層通常較厚以利附著 | `PrintSettings` |
| 線寬 | 一條擠出線的寬度，預設 0.45 mm | `PrintSettings` |
| 外牆／內牆 | 沿輪廓的封閉路徑；最外圈決定外觀 | `PathKind` |
| 實心層（skin） | 頂面與底面填滿的部分 | `ToolpathGenerator` |
| 填充（infill） | 內部的疏鬆線條，用密度表示 | `LineFiller` |
| 懸空（overhang） | 下方沒有材料支撐的部分 | 08 章第 6 節 |
| 支撐（support） | 為懸空處加印、印完拆除的結構 | `SupportGenerator` |
| 空移（travel） | 不擠出的移動 | `MotionType` |
| 回抽（retraction）／回填（prime） | 空移前把線材抽回，之後推回，避免牽絲 | `PrintPlanner` |
| 接縫（seam，外牆） | 每圈外牆的起點，會留下小痕跡 | `PrintSettings.SeamAngle` |
| 裙邊（skirt／brim） | 模型外圍的額外線條；本專案不支援 | 01 章範圍外、12 章練習 D |
| 橋接（bridging） | 兩端有支點時直接拉線跨越；本專案不支援 | 01 章範圍外 |
| 薄壁 | 比線寬還窄而印不出來的部分 | `ToolpathGenerator.FindThinAreas()` |
| 進給速度（feed） | G-code 的 F，單位為 mm/分 | `PlannedPath.Feed` |
| jerk、junction deviation | 韌體處理轉角速度的方式；估時未模擬 | 08 章第 8 節 |

## 幾何術語

| 名詞 | 說明 | 出現位置 |
|---|---|---|
| 網格（mesh） | 由頂點與三角形組成的表面 | `src/LayerSmith.Core/Geometry/Mesh.cs` |
| 退化三角形 | 面積為 0 的三角形 | `DegenerateRemover` |
| 流形（manifold） | 每條邊恰好由兩個面共用 | `EdgeTable` |
| 非流形邊 | 三個以上的面共用的邊，無法判斷內外 | `EdgeTable.NonManifold` |
| 破洞 | 只有一個面使用的邊所圍成的缺口 | `HoleFiller` |
| 半邊（half-edge） | 某個三角形的某條有方向的邊 | `EdgeTable` |
| 殼（shell） | 以共用邊相連的一組面 | `ShellBuilder` |
| 空腔 | 包在實體內的反向殼，不填滿 | `ShellNesting` |
| 有號體積 | 面朝外為正、朝內為負的體積 | `ShellVolume` |
| 環繞數（winding number） | 曲面或輪廓繞某點幾圈，用來判斷內外 | `SolidQueries.WindingNumber()` |
| 偏移（offset） | 把輪廓往外擴或往內縮固定距離 | `Region.Offset()` |
| 開運算 | 先內縮再外擴，細窄部分會消失 | `ToolpathGenerator.FindThinAreas()` |
| 直角接合（miter） | 偏移時讓轉角保持尖銳的接法 | `Region` |
| 割耳法（ear clipping） | 逐一切下多邊形的「耳朵」來三角化 | `PolygonTriangulator` |

## 專案自訂名稱

| 名稱 | 說明 | 位置 |
|---|---|---|
| `Region` | 含孔洞的平面區域，封裝 Clipper2 | `src/LayerSmith.Core/Geometry/Region.cs` |
| `RepairedModel` | 修復後的網格，附殼、邊編號與報告 | `src/LayerSmith.Core/Repair/RepairReport.cs` |
| 接縫（`SeamFinder`） | 沒有縫合、但緊鄰的兩圈破洞邊界；與外牆接縫不同 | `src/LayerSmith.Core/Repair/SeamFinder.cs` |
| 虛擬封口 | 只在計算體積時假裝破洞已封住 | `src/LayerSmith.Core/Repair/ShellVolume.cs` |
| `LayerSchedule` | 分層表 | `src/LayerSmith.Core/Slicing/LayerSchedule.cs` |
| `PrintPlan` | 量化並排序後的完整列印計畫 | `src/LayerSmith.Core/Planning/PrintPlan.cs` |
| `GridPoint` | 以 0.001 mm 為單位的整數座標 | 同上 |
| `Motion` | 一個動作，對應一行 G-code | `src/LayerSmith.Core/Planning/Motion.cs` |
| `SliceJob` | 從切層到輸出的完整流程 | `src/LayerSmith.Core/Jobs/SliceJob.cs` |
| `Workspace` | 畫面端的共用狀態 | `src/LayerSmith.Presenters/Workspace.cs` |
| `Revision` | 輸入每變更一次就加一的版本號 | 同上 |
| D1～D27 | 設計決定編號 | `docs/01-系統分析與架構.md` 第 2 節 |

## 技術縮寫

| 縮寫 | 全名 | 說明 |
|---|---|---|
| STL | Stereolithography | 只有三角形的模型格式，不含單位 |
| OBJ | Wavefront OBJ | 文字格式的模型，面可以是多邊形 |
| BVH | Bounding Volume Hierarchy | 包圍盒組成的樹，加速射線與相交查詢 |
| MVP | Model-View-Presenter | 畫面只負責顯示，流程放在 Presenter |
| GDI+ | Graphics Device Interface Plus | Windows 內建的 2D 繪圖 |
| DP | Dynamic Programming | 動態規劃 |
| CI | Continuous Integration | 持續整合，本專案使用 GitHub Actions |
