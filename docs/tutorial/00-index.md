# 切片工坊 LayerSmith 教學文件

**一句話說明**：給社區自造空間志工使用的離線切片工具，讀入 STL／OBJ 模型，先用白話說明模型有什麼問題，再產生 3D 印表機用的 G-code。

**技術棧**：C#／.NET 10、WinForms、MVP、OpenTK（OpenGL 3.3）、GDI+、Clipper2、xUnit v3、GitHub Actions。

**文件對應版本**：`commit 0902f32`（2026-12-23）

這套文件寫給專案擁有者自己：開發結束一段時間後回來，能重新理解專案，並從中帶走可用在別處的技巧。既有的 [系統分析與架構](../01-系統分析與架構.md)、[開發計畫](../02-開發計畫.md)、[測試報告](../03-測試報告.md) 是「決策與驗收紀錄」；這裡則是「導讀與教學」，兩者互補。

## 標記說明

- 📄 **依據**：有出處，例如既有文件、commit 訊息、程式碼註解，或開發對話中的說明。
- 🔍 **推斷**：由程式碼反推，當初不一定這樣想，請以自己的記憶為準。

文中的「需求書」是開發開始時貼在對話中的規格，**沒有收入 repo**，因此引用時會註明「對話中的需求書」。

## 閱讀路線

| 路線 | 時間 | 順序 |
|---|---|---|
| 快速掌握 | 約 30 分鐘 | 本頁 → [03 架構設計](03-architecture.md) → [07 程式內容導讀](07-code-walkthrough.md) 的第 1～3 節 |
| 完整學習 | 約 2～3 小時 | 依編號閱讀，最後做 [12 延伸練習](12-exercises.md) |
| 想學計算幾何 | 約 40 分鐘 | [08 核心演算法](08-algorithms.md) → `src/LayerSmith.Core/Slicing/Slicer.cs` |
| 想學怎麼測試「沒有標準答案」的程式 | 約 30 分鐘 | [09 測試](09-testing.md) → `tests/LayerSmith.Reference/ReferenceGeometry.cs` |
| 想學背景工作、進度與取消 | 約 30 分鐘 | [06 輸出入與資料流](06-api-dataflow.md) 第 5 節 → [07](07-code-walkthrough.md) 第 3 節 |
| 想知道踩過哪些坑 | 約 20 分鐘 | [11 設計取捨與踩坑紀錄](11-tradeoffs-pitfalls.md) |

不熟悉 3D 列印名詞時，隨時查 [名詞對照表](glossary.md)。

## 章節清單

| 章節 | 檔案 | 狀態 |
|---|---|---|
| 01 需求分析 | [01-requirements.md](01-requirements.md) | 已產生 |
| 02 系統分析 | [02-system-analysis.md](02-system-analysis.md) | 已產生 |
| 03 架構設計 | [03-architecture.md](03-architecture.md) | 已產生 |
| 04 技術選型 | [04-tech-stack.md](04-tech-stack.md) | 已產生 |
| 05 資料庫設計 | — | 略過：本專案沒有資料庫，唯一保存的資料是一個 JSON 設定檔，格式寫在 06 章，設定項寫在 10 章 |
| 06 輸出入介面與資料流 | [06-api-dataflow.md](06-api-dataflow.md) | 已產生；本專案沒有 HTTP API，改寫檔案格式、命令列與資料流 |
| 07 程式內容導讀 | [07-code-walkthrough.md](07-code-walkthrough.md) | 已產生 |
| 08 核心演算法 | [08-algorithms.md](08-algorithms.md) | 已產生 |
| 09 測試 | [09-testing.md](09-testing.md) | 已產生 |
| 10 部署與環境設定 | [10-deployment.md](10-deployment.md) | 已產生 |
| 11 設計取捨與踩坑紀錄 | [11-tradeoffs-pitfalls.md](11-tradeoffs-pitfalls.md) | 已產生 |
| 12 延伸練習與自我檢核 | [12-exercises.md](12-exercises.md) | 已產生 |
| 名詞對照表 | [glossary.md](glossary.md) | 已產生 |

## 修訂紀錄

| 日期 | 對應 commit | 更新內容 |
|---|---|---|
| 2026-12-23 | `0902f32` | 初版，全部章節 |
