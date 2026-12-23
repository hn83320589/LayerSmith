using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Presenters;

namespace LayerSmith.Tests.Presenters;

internal sealed class FakeDialogs : IDialogs
{
    public List<string> Errors { get; } = [];
    public List<string> Confirmations { get; } = [];
    public bool Answer { get; set; } = true;
    public string? SavePath { get; set; }
    public string? OpenPath { get; set; }
    public string[] ModelFiles { get; set; } = [];

    public IReadOnlyList<string> AskModelFiles() => ModelFiles;

    public string? AskGcodeToOpen() => OpenPath;

    public string? AskGcodeToSave(string suggestedName) => SavePath;

    public bool Confirm(string message)
    {
        Confirmations.Add(message);
        return Answer;
    }

    public void ShowError(string message) => Errors.Add(message);
}

internal sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

internal sealed class MemoryStore : IProfileStore
{
    public ProfileLibrary Saved { get; private set; } = new();
    public string? Warning { get; init; }
    public Exception? Failure { get; set; }

    public ProfileLoadResult Load() => Failure is null ? new ProfileLoadResult(Saved, Warning) : throw Failure;

    public void Save(ProfileLibrary library) => Saved = Failure is null ? library : throw Failure;
}

internal sealed class FakeMainView : IMainView
{
    public event Action<WorkStep>? StepRequested;
    public event Action? OpenGcodeRequested;
    public event Action? SettingsRequested;
    public event Action<string>? PrinterChosen;
    public event Action<string>? MaterialChosen;

    public (WorkStep Step, bool CanPlace, bool CanSlice) State { get; private set; }
    public string Material { get; private set; } = "";
    public string Printer { get; private set; } = "";
    public string Status { get; private set; } = "";

    public void Request(WorkStep step) => StepRequested!(step);
    public void OpenGcode() => OpenGcodeRequested!();
    public void OpenSettings() => SettingsRequested!();
    public void ChoosePrinter(string name) => PrinterChosen!(name);
    public void ChooseMaterial(string name) => MaterialChosen!(name);

    public void ShowStep(WorkStep step, bool canPlace, bool canSlice) => State = (step, canPlace, canSlice);
    public void ShowProfiles(IReadOnlyList<string> printers, string printer, IReadOnlyList<string> materials, string material) => (Printer, Material) = (printer, material);
    public void ShowStatus(string text) => Status = text;
}

internal sealed class FakeModelView : IModelView
{
    public event Action<LengthUnit>? ImportRequested;
    public event Action? RemoveRequested;
    public event Action<int>? ModelSelected;
    public event Action<int>? IssueSelected;

    public IReadOnlyList<string> Names { get; private set; } = [];
    public int Selected { get; private set; }
    public string Summary { get; private set; } = "";
    public IReadOnlyList<IssueRow> Issues { get; private set; } = [];
    public List<string?> Busy { get; } = [];

    public void Import(LengthUnit unit) => ImportRequested!(unit);
    public void Remove() => RemoveRequested!();
    public void Select(int index) => ModelSelected!(index);
    public void SelectIssue(int index) => IssueSelected!(index);

    public void ShowModels(IReadOnlyList<string> names, int selected) => (Names, Selected) = (names, selected);
    public void ShowReport(string summary, IReadOnlyList<IssueRow> issues) => (Summary, Issues) = (summary, issues);
    public void ShowBusy(string? message) => Busy.Add(message);
}

internal sealed class FakeScene : ISceneView
{
    public event Action<Vec3, Vec3>? Clicked;

    public BuildVolume Volume { get; private set; }
    public IReadOnlyList<SceneModel> Models { get; private set; } = [];
    public IReadOnlyList<SceneMark> Marks { get; private set; } = [];
    public Bounds3? Focus { get; private set; }
    public bool Picking { get; private set; }

    public void Click(Vec3 origin, Vec3 direction) => Clicked!(origin, direction);

    public void ShowVolume(BuildVolume volume) => Volume = volume;
    public void ShowModels(IReadOnlyList<SceneModel> models) => Models = models;
    public void ShowMarks(IReadOnlyList<SceneMark> marks) => Marks = marks;
    public void FocusOn(Bounds3 bounds) => Focus = bounds;
    public void ShowPicking(bool active) => Picking = active;
}

internal sealed class FakePlacementView : IPlacementView
{
    public event Action<double, double>? Moved;
    public event Action<double>? Scaled;
    public event Action<Vec3, double>? Rotated;
    public event Action? LayFlatToggled;
    public event Action? CenterRequested;
    public event Action? ResetRequested;

    public PlacementInfo? Info { get; private set; }
    public IReadOnlyList<string> Warnings { get; private set; } = [];
    public bool LayFlatActive { get; private set; }

    public void Move(double x, double y) => Moved!(x, y);
    public void Scale(double percent) => Scaled!(percent);
    public void Rotate(Vec3 axis, double degrees) => Rotated!(axis, degrees);
    public void ToggleLayFlat() => LayFlatToggled!();
    public void Center() => CenterRequested!();
    public void Reset() => ResetRequested!();

    public void ShowPlacement(PlacementInfo? info) => Info = info;
    public void ShowWarnings(IReadOnlyList<string> warnings) => Warnings = warnings;
    public void ShowLayFlatActive(bool active) => LayFlatActive = active;
}

internal sealed class FakeSliceView : ISliceView
{
    public event Action? SliceRequested;
    public event Action? CancelRequested;
    public event Action? ExportRequested;
    public event Action<int>? RowSelected;

    public Action<double>? OnProgress { get; set; }
    public List<double> Progress { get; } = [];
    public string Stage { get; private set; } = "";
    public string Settings { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public IReadOnlyList<ResultRow> Rows { get; private set; } = [];
    public (bool CanSlice, bool IsRunning, bool CanExport) State { get; private set; }

    public void Slice() => SliceRequested!();
    public void Cancel() => CancelRequested!();
    public void Export() => ExportRequested!();
    public void SelectRow(int index) => RowSelected!(index);

    public void ShowSettings(string summary) => Settings = summary;
    public void ShowState(bool canSlice, bool isRunning, bool canExport) => State = (canSlice, isRunning, canExport);
    public void ShowResult(string summary, IReadOnlyList<ResultRow> rows) => (Summary, Rows) = (summary, rows);

    public void ShowProgress(double fraction, string stage)
    {
        Stage = stage;
        Progress.Add(fraction);
        OnProgress?.Invoke(fraction);
    }
}

internal sealed class FakePreviewView : IPreviewView
{
    public event Action<int>? LayerChanged;
    public event Action<double>? ProgressChanged;

    public int LayerCount { get; private set; }
    public PlanExtent Extent { get; private set; }
    public LayerView? Layer { get; private set; }
    public string Caption { get; private set; } = "";
    public (int Layer, double Progress) Sliders { get; private set; }

    public void SetLayer(int layer) => LayerChanged!(layer);
    public void SetProgress(double progress) => ProgressChanged!(progress);

    public void ShowEmpty() => (LayerCount, Layer) = (0, null);
    public void ShowPlan(int layerCount, BuildVolume volume, PlanExtent extent) => (LayerCount, Extent) = (layerCount, extent);
    public void ShowLayer(LayerView layer, string caption) => (Layer, Caption) = (layer, caption);
    public void ShowSliders(int layer, double progress) => Sliders = (layer, progress);
}

internal sealed class FakeSettingsView : ISettingsView
{
    public event Action<SettingsPage>? PageChosen;
    public event Action<int>? ProfileChosen;
    public event Action? ProfileAdded;
    public event Action? ProfileRemoved;
    public event Action<string, string>? FieldEdited;
    public event Action? SaveRequested;

    public SettingsPage Page { get; private set; }
    public IReadOnlyList<string> Profiles { get; private set; } = [];
    public int Selected { get; private set; }
    public IReadOnlyList<FieldRow> Fields { get; private set; } = [];
    public IReadOnlyList<string> Errors { get; private set; } = [];
    public bool IsOpen { get; private set; }

    public string TextOf(string key) => Fields.Single(f => f.Key == key).Text;
    public void ChoosePage(SettingsPage page) => PageChosen!(page);
    public void ChooseProfile(int index) => ProfileChosen!(index);
    public void Add() => ProfileAdded!();
    public void Remove() => ProfileRemoved!();
    public void Edit(string key, string text) => FieldEdited!(key, text);
    public void Save() => SaveRequested!();

    public void ShowPage(SettingsPage page, IReadOnlyList<string> profiles, int selected, IReadOnlyList<FieldRow> fields) =>
        (Page, Profiles, Selected, Fields) = (page, profiles, selected, fields);

    public void ShowErrors(IReadOnlyList<string> errors) => Errors = errors;
    public void Open() => IsOpen = true;
    public void Close() => IsOpen = false;
}

/// <summary>以假畫面組成的完整程式。</summary>
internal sealed class Harness : IDisposable
{
    public Harness()
    {
        Main = new MainPresenter(MainView, Dialogs, Store, Workspace, () => Settings!.Open());
        Models = new ModelPresenter(ModelView, Scene, Dialogs, Workspace);
        Placement = new PlacementPresenter(PlacementView, Scene, Dialogs, Workspace);
        Preview = new PreviewPresenter(PreviewView, Workspace);
        Slice = new SlicePresenter(SliceView, Dialogs, new ImmediateDispatcher(), Workspace, Preview.GoToLayer);
        Settings = new SettingsPresenter(SettingsView, Dialogs, Store, Workspace);
        Main.Start();
    }

    public string Folder { get; } = Directory.CreateTempSubdirectory("layersmith-ui-").FullName;
    public Workspace Workspace { get; } = new();
    public FakeDialogs Dialogs { get; } = new();
    public MemoryStore Store { get; } = new();
    public FakeMainView MainView { get; } = new();
    public FakeModelView ModelView { get; } = new();
    public FakeScene Scene { get; } = new();
    public FakePlacementView PlacementView { get; } = new();
    public FakeSliceView SliceView { get; } = new();
    public FakePreviewView PreviewView { get; } = new();
    public FakeSettingsView SettingsView { get; } = new();
    public MainPresenter Main { get; }
    public ModelPresenter Models { get; }
    public PlacementPresenter Placement { get; }
    public PreviewPresenter Preview { get; }
    public SlicePresenter Slice { get; }
    public SettingsPresenter Settings { get; }

    public void Add(string name, Mesh mesh) => Workspace.Add(name, MeshRepairer.Repair(mesh));

    public string WriteFile(string name, byte[] data)
    {
        string path = Path.Combine(Folder, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
