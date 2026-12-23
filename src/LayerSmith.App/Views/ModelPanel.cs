using LayerSmith.Core.Import;
using LayerSmith.Core.Repair;
using LayerSmith.Presenters;

namespace LayerSmith.App.Views;

/// <summary>步驟 1 的左側面板。</summary>
internal sealed class ModelPanel : UserControl, IModelView
{
    private readonly ListBox _models = new() { Dock = DockStyle.Fill, Height = 110, IntegralHeight = false, AccessibleName = "模型清單" };
    private readonly ComboBox _unit = Ui.Choice("檔案單位", 90);
    private readonly Button _import, _remove;
    private readonly Label _summary = Ui.Note();
    private readonly MessageList _issues = new() { AccessibleName = "檢查結果" };
    private bool _updating;

    public ModelPanel()
    {
        Dock = DockStyle.Fill;
        _unit.Items.AddRange(["公釐", "英吋"]);
        _unit.SelectedIndex = 0;
        _import = Ui.Action("匯入模型…", () => ImportRequested?.Invoke((LengthUnit)_unit.SelectedIndex), primary: true);
        _remove = Ui.Action("移除", () => RemoveRequested?.Invoke());
        _models.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating && _models.SelectedIndex >= 0)
            {
                ModelSelected?.Invoke(_models.SelectedIndex);
            }
        };
        _issues.Chosen += index => IssueSelected?.Invoke(index);
        Controls.Add(Ui.Stack(
            _issues,
            Ui.Title("模型"),
            Ui.Row(_import, new Label { Text = "單位", AutoSize = true, Margin = new Padding(8, 11, 0, 0) }, _unit),
            _models, Ui.Row(_remove), Ui.Title("檢查結果"), _summary, _issues, Ui.Note("點選項目，3D 畫面會移到問題位置。")));
    }

    public event Action<LengthUnit>? ImportRequested;
    public event Action? RemoveRequested;
    public event Action<int>? ModelSelected;
    public event Action<int>? IssueSelected;

    public void ShowModels(IReadOnlyList<string> names, int selected)
    {
        _updating = true;
        if (!names.SequenceEqual(_models.Items.Cast<string>())) // 選取時不可重建清單，否則會打斷正在進行的選取。
        {
            _models.Items.Clear();
            _models.Items.AddRange([.. names]);
        }

        _models.SelectedIndex = selected;
        _updating = false;
        _remove.Enabled = selected >= 0;
    }

    public void ShowReport(string summary, IReadOnlyList<IssueRow> issues)
    {
        _summary.Text = summary;
        _issues.Show(issues.Select(i => (i.Status switch
        {
            IssueStatus.Fixed => MessageTone.Ok,
            IssueStatus.NotFixed => MessageTone.Error,
            _ => MessageTone.Info,
        }, i.Text)));
    }

    public void ShowBusy(string? message)
    {
        _import.Enabled = message is null;
        UseWaitCursor = message is not null;
        if (message is not null)
        {
            _summary.Text = message;
        }
    }
}
