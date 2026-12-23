using LayerSmith.App.Rendering;
using LayerSmith.Presenters;

namespace LayerSmith.App.Views;

/// <summary>設定對話框；欄位內容完全由 Presenter 提供。</summary>
internal sealed class SettingsDialog : Form, ISettingsView
{
    private readonly Dictionary<SettingsPage, RadioButton> _pages;
    private readonly ComboBox _profiles = Ui.Choice("設定檔", 240);
    private readonly FlowLayoutPanel _profileRow;
    private readonly TableLayoutPanel _fields = new() { ColumnCount = 3, Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(0, 0, 20, 0) };
    private readonly Label _errors = new() { AutoSize = true, ForeColor = Theme.Error, MaximumSize = new Size(640, 0), Margin = new Padding(3, 6, 3, 6) };
    private readonly Form _owner;
    private bool _updating;

    public SettingsDialog(Form owner)
    {
        _owner = owner;
        Text = "設定";
        Font = Ui.Body;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(700, 640);
        MinimumSize = new Size(560, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        _pages = new()
        {
            [SettingsPage.Quality] = PageButton("列印品質", SettingsPage.Quality),
            [SettingsPage.Printer] = PageButton("印表機", SettingsPage.Printer),
            [SettingsPage.Material] = PageButton("材料", SettingsPage.Material),
        };
        _profiles.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating)
            {
                ProfileChosen?.Invoke(_profiles.SelectedIndex);
            }
        };
        _profileRow = Ui.Row(_profiles, Ui.Action("複製成新的", () => ProfileAdded?.Invoke()), Ui.Action("刪除", () => ProfileRemoved?.Invoke()));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var cancel = Ui.Action("取消", Close);
        var buttons = Ui.Row(cancel, Ui.Action("儲存", () => SaveRequested?.Invoke(), primary: true));
        buttons.FlowDirection = FlowDirection.RightToLeft;
        buttons.Controls.SetChildIndex(cancel, 1);
        CancelButton = cancel;
        Controls.Add(Ui.Stack(_fields, Ui.Row([.. _pages.Values]), _profileRow, _fields, _errors, buttons));
    }

    public event Action<SettingsPage>? PageChosen;
    public event Action<int>? ProfileChosen;
    public event Action? ProfileAdded;
    public event Action? ProfileRemoved;
    public event Action<string, string>? FieldEdited;
    public event Action? SaveRequested;

    public void ShowPage(SettingsPage page, IReadOnlyList<string> profiles, int selected, IReadOnlyList<FieldRow> fields)
    {
        foreach (var (key, button) in _pages)
        {
            button.Checked = key == page;
        }

        _profileRow.Visible = profiles.Count > 0;
        Ui.Fill(_profiles, profiles, selected, ref _updating);

        _fields.SuspendLayout();
        var old = _fields.Controls.Cast<Control>().ToArray();
        _fields.Controls.Clear();
        Array.ForEach(old, c => c.Dispose());
        _fields.RowStyles.Clear();
        foreach (var field in fields)
        {
            _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var editor = CreateEditor(field);
            var hint = new Label { Text = field.Hint, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(8, 8, 3, 3) };
            _fields.Controls.Add(new Label { Text = field.Label, AutoSize = true, Margin = new Padding(3, 8, 12, 3) });
            if (field.Kind == FieldKind.Multiline) // 多行內容需要寬度，說明改放在上一列。
            {
                _fields.Controls.Add(hint);
                _fields.SetColumnSpan(hint, 2);
                _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                _fields.Controls.Add(editor);
                _fields.SetColumnSpan(editor, 3);
            }
            else
            {
                _fields.Controls.Add(editor);
                _fields.Controls.Add(hint);
            }
        }

        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _fields.ResumeLayout();
    }

    public void ShowErrors(IReadOnlyList<string> errors) => _errors.Text = string.Join("\n", errors);

    void ISettingsView.Open() => ShowDialog(_owner);

    /// <summary>對話框會重複使用，關閉時只隱藏。</summary>
    void ISettingsView.Close() => Close();

    private Control CreateEditor(FieldRow field)
    {
        if (field.Kind == FieldKind.Toggle)
        {
            var toggle = new CheckBox { Checked = bool.Parse(field.Text), AccessibleName = field.Label, Margin = new Padding(3, 6, 3, 3) };
            toggle.CheckedChanged += (_, _) => FieldEdited?.Invoke(field.Key, toggle.Checked.ToString());
            return toggle;
        }

        bool multiline = field.Kind == FieldKind.Multiline;
        var box = new TextBox
        {
            Text = field.Text.ReplaceLineEndings(), AccessibleName = field.Label, Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 3),
            Multiline = multiline, Height = multiline ? 110 : 0, AcceptsReturn = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
        };
        box.TextChanged += (_, _) => FieldEdited?.Invoke(field.Key, box.Text);
        return box;
    }

    private RadioButton PageButton(string text, SettingsPage page) => Ui.Tab(text, () => PageChosen?.Invoke(page));
}
