using LayerSmith.Core.Geometry;
using LayerSmith.Core.Placement;

namespace LayerSmith.Presenters;

/// <summary>步驟 2：移動、旋轉、縮放、選面貼平，並提醒超界或重疊。</summary>
public sealed class PlacementPresenter
{
    private readonly IPlacementView _view;
    private readonly ISceneView _scene;
    private readonly IDialogs _dialogs;
    private readonly Workspace _workspace;
    private bool _picking;

    public PlacementPresenter(IPlacementView view, ISceneView scene, IDialogs dialogs, Workspace workspace)
    {
        (_view, _scene, _dialogs, _workspace) = (view, scene, dialogs, workspace);
        view.Moved += (x, y) => Edit(p => p with { X = x, Y = y });
        view.Scaled += Scale;
        view.Rotated += (axis, degrees) => Edit(p => p.Rotate(axis, degrees));
        view.CenterRequested += () => Edit(p => p with { X = workspace.Volume.X / 2, Y = workspace.Volume.Y / 2 });
        view.ResetRequested += () => Edit(p => new ModelPlacement(p.X, p.Y));
        view.LayFlatToggled += () => SetPicking(!_picking && workspace.Selected is not null);
        scene.Clicked += Click;
        workspace.ModelsChanged += CheckPlacement;
        workspace.SelectionChanged += Refresh;
        workspace.LibraryChanged += () =>
        {
            scene.ShowVolume(workspace.Volume);
            CheckPlacement();
        };
        scene.ShowVolume(workspace.Volume);
        Refresh();
    }

    /// <summary>最近一次的超界與重疊檢查；測試用來等待完成。</summary>
    public Task Checking { get; private set; } = Task.CompletedTask;

    private void Edit(Func<ModelPlacement, ModelPlacement> change)
    {
        if (_workspace.Selected is { } model)
        {
            _workspace.PlaceSelected(change(model.Placement));
        }
    }

    private void Scale(double percent)
    {
        double scale = percent / 100;
        if (scale is >= ModelPlacement.MinScale and <= ModelPlacement.MaxScale)
        {
            Edit(p => p with { Scale = scale });
            return;
        }

        _dialogs.ShowError($"縮放比例必須介於 {ModelPlacement.MinScale * 100}% 到 {ModelPlacement.MaxScale * 100}%。");
        Refresh();
    }

    /// <summary>貼平模式下，點到的面轉為朝下；平時則選取點到的模型。</summary>
    private void Click(Vec3 origin, Vec3 direction)
    {
        var hit = _workspace.Models
            .Select((model, index) => (index, pick: model.Pick(origin, direction)))
            .Where(x => x.pick is not null)
            .Select(x => (x.index, pick: x.pick!.Value))
            .OrderBy(x => x.pick.Distance)
            .Cast<(int Index, (double Distance, Vec3 WorldNormal) Pick)?>()
            .FirstOrDefault();
        if (hit is not { } h)
        {
            return;
        }

        _workspace.Select(h.Index);
        if (_picking)
        {
            SetPicking(false);
            Edit(p => p.LayFlat(h.Pick.WorldNormal));
        }
    }

    private void SetPicking(bool active)
    {
        _picking = active;
        _view.ShowLayFlatActive(active);
        _scene.ShowPicking(active);
    }

    private void Refresh()
    {
        _scene.ShowModels([.. _workspace.Models.Select((m, i) => new SceneModel(m.PlacedMesh, i == _workspace.SelectedIndex))]);
        if (_workspace.Selected is not { } model)
        {
            SetPicking(false);
            _view.ShowPlacement(null);
            return;
        }

        var placement = model.Placement;
        _view.ShowPlacement(new PlacementInfo(placement.X, placement.Y, placement.Scale * 100, model.PlacedBounds.Size));
    }

    /// <summary>大型模型的重疊檢查需要時間，因此在背景執行；只採用最新一次的結果。</summary>
    private async void CheckPlacement()
    {
        Checking = CheckAsync();
        await Checking; // 必須等待，未預期的錯誤才會送到畫面執行緒顯示，而不是無聲消失。
    }

    private async Task CheckAsync()
    {
        int revision = _workspace.Revision;
        var models = _workspace.Models.Select(m => (m.Name, m.PlacedMesh)).ToArray();
        var volume = _workspace.Volume;
        var issues = await Task.Run(() => PlacementChecker.Check(models, volume));
        if (revision == _workspace.Revision)
        {
            _view.ShowWarnings([.. issues.Select(i => i.Message)]);
        }
    }
}
