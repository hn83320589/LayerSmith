using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Repair;

namespace LayerSmith.Presenters;

public enum WorkStep
{
    Import,
    Place,
    Slice,
}

/// <summary>檔案選擇與訊息。測試以假物件取代。</summary>
public interface IDialogs
{
    IReadOnlyList<string> AskModelFiles();

    string? AskGcodeToOpen();

    string? AskGcodeToSave(string suggestedName);

    bool Confirm(string message);

    void ShowError(string message);
}

public interface IMainView
{
    event Action<WorkStep>? StepRequested;
    event Action? OpenGcodeRequested;
    event Action? SettingsRequested;
    event Action<string>? PrinterChosen;
    event Action<string>? MaterialChosen;

    void ShowStep(WorkStep step, bool canPlace, bool canSlice);

    void ShowProfiles(IReadOnlyList<string> printers, string printer, IReadOnlyList<string> materials, string material);

    void ShowStatus(string text);
}

/// <summary>檢查結果的一列。</summary>
public sealed record IssueRow(IssueStatus Status, string Text, bool HasLocation);

public interface IModelView
{
    event Action<LengthUnit>? ImportRequested;
    event Action? RemoveRequested;
    event Action<int>? ModelSelected;
    event Action<int>? IssueSelected;

    void ShowModels(IReadOnlyList<string> names, int selected);

    void ShowReport(string summary, IReadOnlyList<IssueRow> issues);

    /// <summary>message 為 null 表示閒置。</summary>
    void ShowBusy(string? message);
}

public sealed record SceneModel(Mesh Mesh, bool IsSelected);

public enum MarkStyle
{
    Fixed,
    NotFixed,
    Active,
}

/// <summary>要標示在模型上的一段折線，為底板座標。</summary>
public sealed record SceneMark(Vec3[] Points, MarkStyle Style);

public interface ISceneView
{
    /// <summary>使用者點了畫面；參數為底板座標中的視線起點與方向。</summary>
    event Action<Vec3, Vec3>? Clicked;

    void ShowVolume(BuildVolume volume);

    void ShowModels(IReadOnlyList<SceneModel> models);

    void ShowMarks(IReadOnlyList<SceneMark> marks);

    void FocusOn(Bounds3 bounds);

    void ShowPicking(bool active);
}

public sealed record PlacementInfo(double X, double Y, double ScalePercent, Vec3 Size);

public interface IPlacementView
{
    event Action<double, double>? Moved;
    event Action<double>? Scaled;
    event Action<Vec3, double>? Rotated;
    event Action? LayFlatToggled;
    event Action? CenterRequested;
    event Action? ResetRequested;

    /// <summary>info 為 null 表示沒有選取模型。</summary>
    void ShowPlacement(PlacementInfo? info);

    void ShowWarnings(IReadOnlyList<string> warnings);

    void ShowLayFlatActive(bool active);
}

/// <summary>切片結果的一列。Layer 不為 null 時可點選跳到該層。</summary>
public sealed record ResultRow(bool IsError, string Text, int? Layer);

public interface ISliceView
{
    event Action? SliceRequested;
    event Action? CancelRequested;
    event Action? ExportRequested;
    event Action<int>? RowSelected;

    void ShowSettings(string summary);

    void ShowState(bool canSlice, bool isRunning, bool canExport);

    void ShowProgress(double fraction, string stage);

    void ShowResult(string summary, IReadOnlyList<ResultRow> rows);
}

/// <summary>所有路徑的平面範圍，單位為公釐。</summary>
public readonly record struct PlanExtent(double MinX, double MinY, double MaxX, double MaxY)
{
    public static PlanExtent Of(PrintPlan plan)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var p in plan.Layers.SelectMany(l => l.Paths).SelectMany(p => p.Points))
        {
            (minX, minY, maxX, maxY) = (Math.Min(minX, p.X), Math.Min(minY, p.Y), Math.Max(maxX, p.X), Math.Max(maxY, p.Y));
        }

        const double unit = GridPoint.UnitsPerMm;
        return minX > maxX ? default : new PlanExtent(minX / unit, minY / unit, maxX / unit, maxY / unit);
    }
}

/// <summary>層內進度：前 CompletePaths 條已完成，下一條畫到第 Segments 段後再到 Head。</summary>
public readonly record struct LayerCut(int CompletePaths, int Segments, GridPoint Head);

/// <summary>一層的預覽內容。Cut 為 null 表示整層都已完成。</summary>
public sealed record LayerView(
    PlannedLayer Layer, double LineWidthMm, LayerCut? Cut, IReadOnlyList<GridPoint[]> ThinAreas, IReadOnlyList<GridPoint[]> UnsupportedAreas);

public interface IPreviewView
{
    event Action<int>? LayerChanged;

    /// <summary>層內進度，0 到 1。</summary>
    event Action<double>? ProgressChanged;

    void ShowEmpty();

    /// <summary>載入新的列印計畫，並讓畫面剛好容納所有路徑。</summary>
    void ShowPlan(int layerCount, BuildVolume volume, PlanExtent extent);

    void ShowLayer(LayerView layer, string caption);

    void ShowSliders(int layer, double progress);
}

public interface ISettingsView
{
    event Action<SettingsPage>? PageChosen;
    event Action<int>? ProfileChosen;
    event Action? ProfileAdded;
    event Action? ProfileRemoved;
    event Action<string, string>? FieldEdited;
    event Action? SaveRequested;

    void ShowPage(SettingsPage page, IReadOnlyList<string> profiles, int selected, IReadOnlyList<FieldRow> fields);

    void ShowErrors(IReadOnlyList<string> errors);

    /// <summary>顯示對話框，直到關閉。</summary>
    void Open();

    void Close();
}
