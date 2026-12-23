using System.Globalization;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Placement;

namespace LayerSmith.Presenters;

/// <summary>步驟 3：切片、取消、匯出，並以白話列出結果與警告。</summary>
public sealed class SlicePresenter
{
    private readonly ISliceView _view;
    private readonly IDialogs _dialogs;
    private readonly IUiDispatcher _dispatcher;
    private readonly Workspace _workspace;
    private readonly Action<int> _goToLayer;
    private IReadOnlyList<ResultRow> _rows = [];
    private CancellationTokenSource? _running;

    public SlicePresenter(ISliceView view, IDialogs dialogs, IUiDispatcher dispatcher, Workspace workspace, Action<int> goToLayer)
    {
        (_view, _dialogs, _dispatcher, _workspace, _goToLayer) = (view, dialogs, dispatcher, workspace, goToLayer);
        view.SliceRequested += async () => await SliceAsync();
        view.CancelRequested += Cancel;
        view.ExportRequested += async () => await ExportAsync();
        view.RowSelected += index =>
        {
            if (_rows[index].Layer is { } layer)
            {
                _goToLayer(layer);
            }
        };
        workspace.ModelsChanged += OnInputChanged;
        workspace.LibraryChanged += OnInputChanged;
        workspace.PreviewChanged += ShowResult;
        OnInputChanged();
        ShowResult();
    }

    /// <summary>進行中的切片或匯出；關閉程式前要等它收尾，才不會留下暫存檔。</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    public void Cancel() => _running?.Cancel();

    public async Task SliceAsync()
    {
        if (_running is not null || _workspace.Models.Count == 0)
        {
            return;
        }

        int revision = _workspace.Revision;
        var models = _workspace.Models;
        var request = new SliceRequest(
            [.. models.Select(m => m.Placed)], _workspace.Library.Settings, _workspace.Library.CurrentPrinter, _workspace.Library.CurrentMaterial);
        var placed = models.Select(m => (m.Name, m.PlacedMesh)).ToArray();
        string title = Path.GetFileNameWithoutExtension(models[0].Name);
        var volume = _workspace.Volume;

        var content = await RunAsync("切片", (progress, cancellation) =>
        {
            var warnings = PlacementChecker.Check(placed, volume).Select(i => i.Message).ToArray();
            var outcome = SliceJob.Run(request, progress, cancellation);
            return new PreviewContent(title, outcome.Plan, outcome.FilamentMm, outcome.Seconds, warnings, outcome);
        });
        if (content is null)
        {
            return;
        }

        if (revision == _workspace.Revision)
        {
            _workspace.SetPreview(content);
        }
        else
        {
            _view.ShowProgress(0, "模型或設定已變更，請重新切片。"); // 變更發生在工作剛完成的瞬間，來不及取消。
        }
    }

    public async Task ExportAsync()
    {
        if (_running is not null || _workspace.Preview is not { Outcome: { ExportError: null } outcome } content)
        {
            return;
        }

        string[] warnings = [.. Unfixed(), .. content.Notes, .. outcome.Issues.Where(i => IsWarning(i.Kind)).Select(i => i.Message)];
        if (warnings.Length > 0 && !_dialogs.Confirm("匯出前請確認以下事項：\n\n• " + string.Join("\n• ", warnings) + "\n\n仍要匯出嗎？"))
        {
            return;
        }

        if (_dialogs.AskGcodeToSave(content.Title + ".gcode") is not { } path)
        {
            return;
        }

        string? done = await RunAsync("匯出", (progress, cancellation) =>
        {
            SliceJob.Export(outcome, path, progress, cancellation);
            return $"已匯出到 {path}";
        });
        if (done is not null)
        {
            _view.ShowProgress(1, done);
        }
    }

    private IEnumerable<string> Unfixed() => _workspace.Models
        .Where(m => m.Source.Report.HasUnfixedIssues)
        .Select(m => $"「{m.Name}」有無法自動修復的問題，成品可能與模型不同。");

    /// <summary>在背景執行；取消或失敗時傳回 null，並已告知使用者。</summary>
    private async Task<T?> RunAsync<T>(string action, Func<IProgress<JobProgress>, CancellationToken, T> work)
        where T : class
    {
        using var cancellation = new CancellationTokenSource();
        _running = cancellation;
        var finished = new TaskCompletionSource();
        Running = finished.Task;
        ShowState();
        var progress = new DispatchedProgress(_dispatcher, p =>
        {
            if (_running == cancellation && !cancellation.IsCancellationRequested) // 忽略取消後才送達的進度。
            {
                _view.ShowProgress(p.Fraction, p.Stage);
            }
        });
        string status = $"{action}完成。";
        double fraction = 1;
        try
        {
            return await Task.Run(() => work(progress, cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            (status, fraction) = ($"已取消{action}。", 0);
            return null;
        }
        catch (Exception ex) when (ErrorText.IsExpected(ex))
        {
            (status, fraction) = ($"{action}失敗。", 0);
            _dialogs.ShowError($"{action}失敗：{ErrorText.Describe(ex)}");
            return null;
        }
        finally
        {
            _running = null;
            finished.SetResult();
            _view.ShowProgress(fraction, status);
            ShowState();
        }
    }

    /// <summary>輸入變了，正在進行的工作已沒有意義。</summary>
    private void OnInputChanged()
    {
        Cancel();
        var s = _workspace.Library.Settings;
        _view.ShowSettings(string.Create(CultureInfo.InvariantCulture,
            $"層高 {s.LayerHeight:0.###} mm・外牆 {s.WallCount} 圈\n填充 {s.InfillDensity * 100:0.#}%・支撐{(s.SupportEnabled ? "開啟" : "關閉")}"));
        ShowState();
    }

    private void ShowState() => _view.ShowState(
        canSlice: _running is null && _workspace.Models.Count > 0,
        isRunning: _running is not null,
        canExport: _running is null && _workspace.Preview is { Outcome.ExportError: null });

    private void ShowResult()
    {
        ShowState();
        if (_workspace.Preview is not { } content)
        {
            _rows = [];
            _view.ShowResult("按「切片」產生列印路徑。", _rows);
            return;
        }

        _rows =
        [
            .. (content.Outcome?.Issues ?? []).Select(i => new ResultRow(i.BlocksExport, i.Message, i.Layers.Count > 0 ? Worst(i) : null)),
            .. content.Notes.Select(n => new ResultRow(false, n, null)),
        ];
        double grams = content.Outcome?.WeightGrams ?? _workspace.Library.CurrentMaterial.WeightOf(content.FilamentMm);
        _view.ShowResult(string.Create(CultureInfo.InvariantCulture,
            $"{content.Title}：{content.Plan.Layers.Count} 層\n預估時間 {FormatTime(content.Seconds)}（不含加熱）\n線材 {content.FilamentMm / 1000:0.00} m・約 {grams:0.0} g"), _rows);

        static int Worst(SliceIssue issue) => issue.Layers.MaxBy(l => l.Value).Layer;
    }

    private static bool IsWarning(SliceIssueKind kind) => kind is SliceIssueKind.ThinWall or SliceIssueKind.MissingSupport or SliceIssueKind.JoinedGap;

    public static string FormatTime(double seconds)
    {
        long minutes = (long)Math.Round(seconds / 60);
        return minutes < 1 ? "不到 1 分鐘" : minutes < 60 ? $"{minutes} 分鐘" : $"{minutes / 60} 小時 {minutes % 60} 分鐘";
    }
}
