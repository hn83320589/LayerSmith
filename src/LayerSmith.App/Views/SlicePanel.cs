using LayerSmith.Presenters;

namespace LayerSmith.App.Views;

/// <summary>步驟 3 的左側面板。</summary>
internal sealed class SlicePanel : UserControl, ISliceView
{
    private readonly Label _settings = Ui.Note(), _summary = Ui.Note(), _stage = Ui.Note();
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Maximum = 1000, Height = 14, Style = ProgressBarStyle.Continuous, AccessibleName = "進度" };
    private readonly MessageList _rows = new() { AccessibleName = "注意事項" };
    private readonly Button _slice, _cancel, _export;

    public SlicePanel(Action openSettings)
    {
        Dock = DockStyle.Fill;
        _slice = Ui.Action("切片", () => SliceRequested?.Invoke(), primary: true);
        _cancel = Ui.Action("取消", () => CancelRequested?.Invoke());
        _export = Ui.Action("匯出 G-code…", () => ExportRequested?.Invoke());
        _rows.Chosen += index => RowSelected?.Invoke(index);
        _summary.ForeColor = SystemColors.ControlText;
        Controls.Add(Ui.Stack(
            _rows,
            Ui.Title("列印設定"), _settings, Ui.Row(Ui.Action("修改設定…", openSettings)),
            Ui.Title("切片"), Ui.Row(_slice, _cancel, _export), _progress, _stage,
            Ui.Title("結果"), _summary, _rows, Ui.Note("點選項目會跳到最嚴重的一層。")));
    }

    public event Action? SliceRequested;
    public event Action? CancelRequested;
    public event Action? ExportRequested;
    public event Action<int>? RowSelected;

    public void ShowSettings(string summary) => _settings.Text = summary;

    public void ShowState(bool canSlice, bool isRunning, bool canExport) =>
        (_slice.Enabled, _cancel.Enabled, _export.Enabled) = (canSlice, isRunning, canExport);

    public void ShowProgress(double fraction, string stage)
    {
        _progress.Value = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 1000);
        _stage.Text = stage;
    }

    public void ShowResult(string summary, IReadOnlyList<ResultRow> rows)
    {
        _summary.Text = summary;
        _rows.Show(rows.Select(r => (r.IsError ? MessageTone.Error : MessageTone.Warning, r.Text)));
    }
}
