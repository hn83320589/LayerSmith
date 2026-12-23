using LayerSmith.Core.Gcode;
using LayerSmith.Core.Settings;

namespace LayerSmith.Presenters;

/// <summary>主視窗：步驟切換、設定檔選單、開啟既有的 G-code。</summary>
public sealed class MainPresenter
{
    private readonly IMainView _view;
    private readonly IDialogs _dialogs;
    private readonly IProfileStore _store;
    private readonly Workspace _workspace;
    private WorkStep _step = WorkStep.Import;

    public MainPresenter(IMainView view, IDialogs dialogs, IProfileStore store, Workspace workspace, Action openSettings)
    {
        (_view, _dialogs, _store, _workspace) = (view, dialogs, store, workspace);
        view.StepRequested += GoTo;
        view.SettingsRequested += openSettings;
        view.OpenGcodeRequested += async () => await OpenGcodeAsync();
        view.PrinterChosen += name => Choose(workspace.Library with { SelectedPrinter = name });
        view.MaterialChosen += name => Choose(workspace.Library with { SelectedMaterial = name });
        workspace.LibraryChanged += ShowProfiles;
        workspace.ModelsChanged += () =>
        {
            Refresh();
            ShowModelStatus();
        };
        workspace.PreviewChanged += Refresh;
    }

    public WorkStep Step => _step;

    private bool CanPlace => _workspace.Models.Count > 0;
    private bool CanSlice => CanPlace || _workspace.Preview is not null;

    /// <summary>讀取設定檔並顯示初始畫面。</summary>
    public void Start()
    {
        string? warning;
        try
        {
            (var library, warning) = _store.Load();
            _workspace.Library = library;
        }
        catch (Exception ex) when (ErrorText.IsExpected(ex))
        {
            warning = $"無法讀取設定檔，已改用預設值。{ErrorText.Describe(ex)}";
            ShowProfiles();
        }

        Refresh();
        ShowModelStatus();
        if (warning is not null)
        {
            _dialogs.ShowError(warning);
        }
    }

    public void GoTo(WorkStep step)
    {
        if (step switch { WorkStep.Place => CanPlace, WorkStep.Slice => CanSlice, _ => true })
        {
            _step = step;
        }

        Refresh();
    }

    public async Task OpenGcodeAsync()
    {
        if (_dialogs.AskGcodeToOpen() is { } path)
        {
            await OpenGcodeAsync(path);
        }
    }

    public async Task OpenGcodeAsync(string path)
    {
        string name = Path.GetFileName(path);
        _view.ShowStatus($"正在讀取 {name}…");
        try
        {
            var file = await Task.Run(() =>
            {
                using var reader = new StreamReader(path);
                return GcodeReader.Read(reader);
            });
            _workspace.SetPreview(new PreviewContent(name, file.Plan, file.FilamentMm + file.CustomFilamentMm, file.Seconds, file.Warnings));
            GoTo(WorkStep.Slice);
            _view.ShowStatus($"已開啟 {name}。");
        }
        catch (Exception ex) when (ErrorText.IsExpected(ex))
        {
            _view.ShowStatus($"無法開啟 {name}。");
            _dialogs.ShowError($"無法開啟「{name}」：{ErrorText.Describe(ex)}");
        }
    }

    private void Choose(ProfileLibrary library)
    {
        _workspace.Library = library;
        try
        {
            _store.Save(library);
        }
        catch (Exception ex) when (ErrorText.IsExpected(ex))
        {
            _dialogs.ShowError($"選擇已套用，但無法儲存，下次開啟會恢復原本的選擇。{ErrorText.Describe(ex)}");
        }
    }

    private void Refresh()
    {
        if ((_step == WorkStep.Place && !CanPlace) || (_step == WorkStep.Slice && !CanSlice))
        {
            _step = WorkStep.Import;
        }

        _view.ShowStep(_step, CanPlace, CanSlice);
    }

    private void ShowModelStatus() => _view.ShowStatus(CanPlace ? $"共 {_workspace.Models.Count} 個模型。" : "請匯入 STL 或 OBJ 模型開始。");

    private void ShowProfiles()
    {
        var library = _workspace.Library;
        _view.ShowProfiles(
            [.. library.Printers.Select(p => p.Name)], library.CurrentPrinter.Name,
            [.. library.Materials.Select(m => m.Name)], library.CurrentMaterial.Name);
    }
}
