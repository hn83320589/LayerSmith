using LayerSmith.App.Rendering;
using LayerSmith.Core.Placement;
using LayerSmith.Presenters;

namespace LayerSmith.App.Views;

/// <summary>逐層 2D 預覽與兩個滑桿。</summary>
internal sealed class PreviewPanel : UserControl, IPreviewView
{
    private const int ProgressSteps = 1000;

    private readonly Canvas _canvas = new();
    private readonly Label _caption = new() { AutoSize = true, Margin = new Padding(8, 8, 8, 4) };
    private readonly TrackBar _layer = new() { Orientation = Orientation.Vertical, Dock = DockStyle.Fill, TickStyle = TickStyle.None, AccessibleName = "層" };
    private readonly TrackBar _progress = new()
    {
        Dock = DockStyle.Fill, Maximum = ProgressSteps, Value = ProgressSteps, SmallChange = 5, LargeChange = 50, TickStyle = TickStyle.None, AccessibleName = "層內進度",
    };
    private bool _updating;

    public PreviewPanel()
    {
        Dock = DockStyle.Fill;
        _layer.ValueChanged += (_, _) => Notify(() => LayerChanged?.Invoke(_layer.Value));
        _progress.ValueChanged += (_, _) => Notify(() => ProgressChanged?.Invoke(_progress.Value / (double)ProgressSteps));

        var bottom = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.Controls.Add(new Label { Text = "層內進度", AutoSize = true, Margin = new Padding(8, 8, 0, 0) });
        bottom.Controls.Add(_progress);

        var layout = new TableLayoutPanel { ColumnCount = 2, RowCount = 4, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_caption, 0, 0);
        layout.Controls.Add(new Label { Text = "層", AutoSize = true, Anchor = AnchorStyles.None }, 1, 0);
        layout.Controls.Add(_canvas, 0, 1);
        layout.Controls.Add(_layer, 1, 1);
        layout.Controls.Add(bottom, 0, 2);
        layout.Controls.Add(CreateLegend(), 0, 3);
        Controls.Add(layout);
        ShowEmpty();
    }

    public event Action<int>? LayerChanged;
    public event Action<double>? ProgressChanged;

    public void ShowEmpty()
    {
        _caption.Text = "還沒有可以預覽的內容。按左側的「切片」，或開啟既有的 G-code。";
        (_layer.Enabled, _progress.Enabled) = (false, false);
        _canvas.Show(null);
    }

    public void ShowPlan(int layerCount, BuildVolume volume, PlanExtent extent)
    {
        _updating = true;
        _layer.Value = 0;
        _layer.Maximum = Math.Max(0, layerCount - 1);
        _layer.LargeChange = Math.Max(1, layerCount / 20);
        _updating = false;
        (_layer.Enabled, _progress.Enabled) = (true, true);
        _canvas.SetPlan(volume, extent);
    }

    public void ShowLayer(LayerView layer, string caption)
    {
        _caption.Text = caption;
        _canvas.Show(layer);
    }

    public void ShowSliders(int layer, double progress)
    {
        _updating = true;
        _layer.Value = layer;
        _progress.Value = (int)Math.Round(progress * ProgressSteps);
        _updating = false;
    }

    private void Notify(Action notify)
    {
        if (!_updating)
        {
            notify();
        }
    }

    private static FlowLayoutPanel CreateLegend()
    {
        var legend = Ui.Row([
            .. Theme.Kinds.SelectMany(k => Entry(Theme.ColorOf(k), Theme.NameOf(k))),
            .. Entry(Theme.ThinArea, "印不出的薄處"), .. Entry(Theme.UnsupportedArea, "沒有支撐的懸空"),
        ]);
        legend.Margin = new Padding(6, 0, 0, 8);
        return legend;

        static Control[] Entry(Color color, string name) =>
        [
            new Panel { BackColor = Color.FromArgb(255, color), Size = new Size(16, 16), Margin = new Padding(6, 5, 2, 0) },
            new Label { Text = name, AutoSize = true, Margin = new Padding(0, 3, 6, 0) },
        ];
    }

    /// <summary>可縮放、平移的畫布。</summary>
    private sealed class Canvas : Control
    {
        private readonly LayerRenderer _renderer = new();
        private BuildVolume _volume = new(220, 220, 250);
        private PlanExtent _extent;
        private Viewport? _viewport; // null 表示自動配合視窗大小。
        private LayerView? _layer;
        private Point _last;

        public Canvas()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
            AccessibleName = "逐層預覽（滾輪縮放、拖曳平移、點兩下還原）";
        }

        private Viewport Current => _viewport ?? Viewport.Fit(_extent, ClientSize);

        public void SetPlan(BuildVolume volume, PlanExtent extent) => (_volume, _extent, _viewport) = (volume, extent, null);

        public void Show(LayerView? layer)
        {
            _layer = layer;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_layer is null || ClientSize.Width < 1 || ClientSize.Height < 1)
            {
                e.Graphics.Clear(Theme.Canvas);
                return;
            }

            _renderer.Draw(e.Graphics, _layer, Current, ClientSize, _volume);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _last = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Button != MouseButtons.None && e.Location != _last)
            {
                SetViewport(Current.Pan(e.X - _last.X, e.Y - _last.Y));
                _last = e.Location;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            SetViewport(Current.ZoomAt(e.Location, Math.Pow(1.2, e.Delta / 120.0), ClientSize));
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            SetViewport(null);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _renderer.Dispose();
            }

            base.Dispose(disposing);
        }

        private void SetViewport(Viewport? viewport)
        {
            _viewport = viewport;
            Invalidate();
        }
    }
}
