using System.Globalization;
using LayerSmith.Core.Geometry;
using LayerSmith.Presenters;

namespace LayerSmith.App.Views;

/// <summary>步驟 2 的左側面板。</summary>
internal sealed class PlacementPanel : UserControl, IPlacementView
{
    private readonly NumericUpDown _x = Number("X 位置", -5000, 5000), _y = Number("Y 位置", -5000, 5000);
    private readonly NumericUpDown _scale = Number("縮放比例", 0.1m, 100000), _angle = Number("旋轉角度", -360, 360);
    private readonly Label _size = Ui.Note();
    private readonly CheckBox _layFlat = new()
    {
        Text = "選一個面貼平底板", Appearance = Appearance.Button, AutoSize = true, AutoCheck = false, Padding = new Padding(8, 4, 8, 4), FlatStyle = FlatStyle.System,
    };
    private readonly MessageList _warnings = new() { AccessibleName = "擺放警告" };
    private readonly Panel _editors;
    private bool _updating;

    public PlacementPanel()
    {
        Dock = DockStyle.Fill;
        _angle.Value = 90;
        _x.ValueChanged += (_, _) => NotifyMoved();
        _y.ValueChanged += (_, _) => NotifyMoved();
        _scale.ValueChanged += (_, _) =>
        {
            if (!_updating)
            {
                Scaled?.Invoke((double)_scale.Value);
            }
        };
        _layFlat.Click += (_, _) => LayFlatToggled?.Invoke();
        _editors = Ui.Stack(
            null,
            Ui.Title("位置（mm）"), Ui.Row(Caption("X"), _x, Caption("Y"), _y), Ui.Row(Ui.Action("移到中央", () => CenterRequested?.Invoke())),
            Ui.Title("旋轉（度）"),
            Ui.Row(_angle, Turn("繞 X", new Vec3(1, 0, 0)), Turn("繞 Y", new Vec3(0, 1, 0)), Turn("繞 Z", new Vec3(0, 0, 1))), Ui.Row(_layFlat),
            Ui.Title("縮放（%）"), Ui.Row(_scale, Ui.Action("還原旋轉與縮放", () => ResetRequested?.Invoke())), _size);
        _editors.Padding = Padding.Empty;
        _editors.AutoSize = true;
        Controls.Add(Ui.Stack(_warnings, _editors, Ui.Title("擺放檢查"), _warnings));
    }

    public event Action<double, double>? Moved;
    public event Action<double>? Scaled;
    public event Action<Vec3, double>? Rotated;
    public event Action? LayFlatToggled;
    public event Action? CenterRequested;
    public event Action? ResetRequested;

    public void ShowPlacement(PlacementInfo? info)
    {
        _editors.Enabled = info is not null;
        if (info is null)
        {
            _size.Text = "請先選取模型。";
            return;
        }

        _updating = true;
        Set(_x, info.X);
        Set(_y, info.Y);
        Set(_scale, info.ScalePercent);
        _updating = false;
        _size.Text = string.Create(CultureInfo.InvariantCulture, $"目前尺寸 {info.Size.X:0.##} × {info.Size.Y:0.##} × {info.Size.Z:0.##} mm");
    }

    public void ShowWarnings(IReadOnlyList<string> warnings) =>
        _warnings.Show(warnings.Count == 0 ? [(MessageTone.Ok, "位置沒有問題。")] : warnings.Select(w => (MessageTone.Warning, w)));

    public void ShowLayFlatActive(bool active)
    {
        _layFlat.Checked = active;
        _layFlat.Text = active ? "請在 3D 畫面點選要朝下的面（再按一次取消）" : "選一個面貼平底板";
    }

    private void NotifyMoved()
    {
        if (!_updating)
        {
            Moved?.Invoke((double)_x.Value, (double)_y.Value);
        }
    }

    private Button Turn(string text, Vec3 axis) => Ui.Action(text, () => Rotated?.Invoke(axis, (double)_angle.Value));

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 8, 0, 0) };

    private static void Set(NumericUpDown box, double value) => box.Value = Math.Clamp((decimal)value, box.Minimum, box.Maximum);

    private static NumericUpDown Number(string name, decimal min, decimal max) => new()
    {
        AccessibleName = name, Minimum = min, Maximum = max, DecimalPlaces = 2, Width = 92, Margin = new Padding(3, 5, 3, 3),
    };
}
