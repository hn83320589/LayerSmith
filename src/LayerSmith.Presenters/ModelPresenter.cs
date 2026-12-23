using System.Globalization;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Repair;

namespace LayerSmith.Presenters;

/// <summary>步驟 1：匯入模型、列出檢查與修復結果，並在 3D 畫面標示問題位置。</summary>
public sealed class ModelPresenter
{
    private readonly IModelView _view;
    private readonly ISceneView _scene;
    private readonly IDialogs _dialogs;
    private readonly Workspace _workspace;
    private int? _activeIssue;
    private bool _importing;

    public ModelPresenter(IModelView view, ISceneView scene, IDialogs dialogs, Workspace workspace)
    {
        (_view, _scene, _dialogs, _workspace) = (view, scene, dialogs, workspace);
        view.ImportRequested += async unit => await ImportAsync(dialogs.AskModelFiles(), unit);
        view.RemoveRequested += workspace.RemoveSelected;
        view.ModelSelected += workspace.Select;
        view.IssueSelected += SelectIssue;
        workspace.SelectionChanged += () =>
        {
            _activeIssue = null;
            Refresh();
        };
        Refresh();
    }

    public async Task ImportAsync(IReadOnlyList<string> paths, LengthUnit unit)
    {
        if (paths.Count == 0 || _importing)
        {
            return;
        }

        _importing = true;
        var errors = new List<string>();
        try
        {
            foreach (string path in paths)
            {
                string name = Path.GetFileName(path);
                _view.ShowBusy($"正在讀取並檢查 {name}…");
                try
                {
                    _workspace.Add(name, await Task.Run(() => MeshRepairer.Repair(ModelImporter.Load(path, unit))));
                }
                catch (Exception ex) when (ErrorText.IsExpected(ex))
                {
                    errors.Add($"「{name}」：{ErrorText.Describe(ex)}");
                }
            }
        }
        finally
        {
            _importing = false;
            _view.ShowBusy(null);
        }

        if (_workspace.Models.Count > 0)
        {
            _scene.FocusOn(_workspace.Models.Select(m => m.PlacedBounds).Aggregate((a, b) => a.Union(b)));
        }

        if (errors.Count > 0)
        {
            _dialogs.ShowError("無法匯入：\n" + string.Join("\n", errors));
        }
    }

    private void SelectIssue(int index)
    {
        _activeIssue = index;
        ShowMarks();
        if (_workspace.Selected is { } model && model.Source.Report.Issues[index].Locations is { Count: > 0 } locations)
        {
            var bounds = locations.SelectMany(l => l).Aggregate(Bounds3.Empty, (b, p) => b.Include(model.Transform.Apply(p)));
            _scene.FocusOn(bounds);
        }
    }

    private void Refresh()
    {
        _view.ShowModels([.. _workspace.Models.Select(m => m.Name)], _workspace.SelectedIndex);
        if (_workspace.Selected is not { } model)
        {
            _view.ShowReport("尚未匯入模型。", []);
        }
        else
        {
            _view.ShowReport(Summarize(model), [.. model.Source.Report.Issues.Select(i => new IssueRow(i.Status, i.Message, i.Locations.Count > 0))]);
        }

        ShowMarks();
    }

    private void ShowMarks()
    {
        var model = _workspace.Selected;
        _scene.ShowMarks(model is null ? [] :
        [
            .. model.Source.Report.Issues
                .Select((issue, i) => (issue, style: i == _activeIssue ? MarkStyle.Active : issue.Status == IssueStatus.NotFixed ? MarkStyle.NotFixed : MarkStyle.Fixed))
                .Where(x => x.style == MarkStyle.Active || x.issue.Status != IssueStatus.Information)
                .SelectMany(x => x.issue.Locations.Select(l => new SceneMark(Array.ConvertAll(l, p => model.Transform.Apply(p)), x.style))),
        ]);
    }

    private static string Summarize(ModelEntry model)
    {
        // STL 格式本來就重複記錄頂點，合併頂點不代表模型有問題。
        var report = model.Source.Report;
        string verdict = report.HasUnfixedIssues ? "有問題無法自動修復，切片結果可能不正確。"
            : report.Issues.Any(i => i.Status == IssueStatus.Fixed && i.Kind != IssueKind.DuplicateVertices) ? "已自動修復，可以列印。"
            : "沒有發現問題，可以列印。";
        var size = model.PlacedBounds.Size;
        return string.Create(CultureInfo.InvariantCulture,
            $"{verdict}\n尺寸 {size.X:0.##} × {size.Y:0.##} × {size.Z:0.##} mm，{model.Source.Mesh.Triangles.Length:N0} 個三角形");
    }
}
