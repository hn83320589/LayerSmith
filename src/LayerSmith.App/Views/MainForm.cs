using LayerSmith.App.Rendering;
using LayerSmith.Presenters;

namespace LayerSmith.App.Views;

/// <summary>主視窗：上方步驟、左側操作、中央畫面。</summary>
internal sealed class MainForm : Form, IMainView, IDialogs, IUiDispatcher
{
    private const string ModelFilter = "3D 模型 (*.stl;*.obj)|*.stl;*.obj";
    private const string GcodeFilter = "G-code (*.gcode;*.gco;*.g)|*.gcode;*.gco;*.g";

    private readonly Dictionary<WorkStep, RadioButton> _steps;
    private readonly ComboBox _printers = Ui.Choice("印表機", 190), _materials = Ui.Choice("材料", 100);
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private bool _updating;

    public MainForm()
    {
        Text = "切片工坊 LayerSmith";
        Font = Ui.Body;
        BackColor = Theme.Panel;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1280, 820);
        MinimumSize = new Size(960, 640);
        StartPosition = FormStartPosition.CenterScreen;

        ModelPanel = new ModelPanel();
        PlacementPanel = new PlacementPanel();
        SlicePanel = new SlicePanel(() => SettingsRequested?.Invoke());
        _steps = new()
        {
            [WorkStep.Import] = StepButton("1　匯入檢查", WorkStep.Import),
            [WorkStep.Place] = StepButton("2　擺放", WorkStep.Place),
            [WorkStep.Slice] = StepButton("3　切片與預覽", WorkStep.Slice),
        };
        _printers.SelectedIndexChanged += (_, _) => Choose(_printers, PrinterChosen);
        _materials.SelectedIndexChanged += (_, _) => Choose(_materials, MaterialChosen);

        var bar = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 6), BackColor = Color.White };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(Ui.Row([.. _steps.Values]));
        var tools = Ui.Row(
            Caption("印表機"), _printers, Caption("材料"), _materials,
            Ui.Action("設定…", () => SettingsRequested?.Invoke()), Ui.Action("開啟 G-code…", () => OpenGcodeRequested?.Invoke()));
        tools.WrapContents = false;
        bar.Controls.Add(tools);

        var side = new Panel { Dock = DockStyle.Left, Width = 370 };
        side.Controls.AddRange([ModelPanel, PlacementPanel, SlicePanel]);
        var center = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        center.Controls.AddRange([Scene, Preview]);
        var status = new StatusStrip { SizingGrip = true };
        status.Items.Add(_status);
        Controls.AddRange([center, side, bar, status]);
    }

    public ModelPanel ModelPanel { get; }
    public PlacementPanel PlacementPanel { get; }
    public SlicePanel SlicePanel { get; }
    public SceneView Scene { get; } = new();
    public PreviewPanel Preview { get; } = new();

    public event Action<WorkStep>? StepRequested;
    public event Action? OpenGcodeRequested;
    public event Action? SettingsRequested;
    public event Action<string>? PrinterChosen;
    public event Action<string>? MaterialChosen;

    public void ShowStep(WorkStep step, bool canPlace, bool canSlice)
    {
        foreach (var (key, button) in _steps)
        {
            button.Checked = key == step;
        }

        (_steps[WorkStep.Place].Enabled, _steps[WorkStep.Slice].Enabled) = (canPlace, canSlice);
        (ModelPanel.Visible, PlacementPanel.Visible, SlicePanel.Visible) = (step == WorkStep.Import, step == WorkStep.Place, step == WorkStep.Slice);
        (Scene.Visible, Preview.Visible) = (step != WorkStep.Slice, step == WorkStep.Slice);
    }

    public void ShowProfiles(IReadOnlyList<string> printers, string printer, IReadOnlyList<string> materials, string material)
    {
        Ui.Fill(_printers, printers, printers.ToList().IndexOf(printer), ref _updating);
        Ui.Fill(_materials, materials, materials.ToList().IndexOf(material), ref _updating);
    }

    public void ShowStatus(string text) => _status.Text = text;

    public IReadOnlyList<string> AskModelFiles()
    {
        using var dialog = new OpenFileDialog { Filter = ModelFilter, Multiselect = true, Title = "匯入模型" };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileNames : [];
    }

    public string? AskGcodeToOpen()
    {
        using var dialog = new OpenFileDialog { Filter = GcodeFilter, Title = "開啟 G-code" };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    public string? AskGcodeToSave(string suggestedName)
    {
        using var dialog = new SaveFileDialog { Filter = GcodeFilter, FileName = suggestedName, DefaultExt = "gcode", Title = "匯出 G-code" };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    public bool Confirm(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public void ShowError(string message) => MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);

    public void Post(Action action)
    {
        if (IsHandleCreated && !IsDisposed) // 視窗關閉後送達的進度已沒有意義。
        {
            BeginInvoke(action);
        }
    }

    private void Choose(ComboBox box, Action<string>? notify)
    {
        if (!_updating && box.SelectedItem is string name)
        {
            notify?.Invoke(name);
        }
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(8, 10, 0, 0) };

    private RadioButton StepButton(string text, WorkStep step)
    {
        var button = new RadioButton
        {
            Text = text, Appearance = Appearance.Button, AutoSize = true, AutoCheck = false, Padding = new Padding(12, 4, 12, 4), Margin = new Padding(3),
            FlatStyle = FlatStyle.Flat, Font = new Font(Ui.Body, FontStyle.Bold),
        };
        button.FlatAppearance.BorderColor = Theme.Grid;
        button.FlatAppearance.CheckedBackColor = Color.FromArgb(214, 232, 240);
        button.Click += (_, _) => StepRequested?.Invoke(step);
        return button;
    }
}
