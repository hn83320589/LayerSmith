using LayerSmith.App.Rendering;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Placement;
using LayerSmith.Presenters;
using OpenTK.GLControl;
using OpenTK.Windowing.Common;

namespace LayerSmith.App.Views;

/// <summary>3D 檢視。顯示卡不支援 OpenGL 3.3 時顯示原因，其他功能不受影響。</summary>
internal sealed class SceneView : UserControl, ISceneView
{
    private const int ClickTolerance = 4;

    private readonly Label _hint = new()
    {
        Text = "左鍵拖曳：旋轉　右鍵拖曳：平移　滾輪：縮放　點一下：選取模型", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(8, 10, 8, 0),
    };
    private readonly Panel _host = new() { Dock = DockStyle.Fill };
    private GLControl? _gl;
    private SceneRenderer? _renderer;
    private OrbitCamera _camera = new(new Vec3(110, 110, 0), 450);
    private BuildVolume _volume = new(220, 220, 250);
    private IReadOnlyList<SceneModel> _models = [];
    private IReadOnlyList<SceneMark> _marks = [];
    private Point _pressed, _last;

    public SceneView()
    {
        Dock = DockStyle.Fill;
        Controls.Add(_host);
        var bar = Ui.Row(Ui.Action("看全部", ShowAll), _hint);
        bar.Dock = DockStyle.Bottom;
        Controls.Add(bar);
    }

    public event Action<Vec3, Vec3>? Clicked;

    /// <summary>無法使用 3D 檢視的原因；null 表示正常或尚未建立。</summary>
    public string? Failure { get; private set; }

    public void ShowVolume(BuildVolume volume)
    {
        _volume = volume;
        Update(r => r.SetVolume(volume));
        ShowAll();
    }

    public void ShowModels(IReadOnlyList<SceneModel> models)
    {
        _models = models;
        Update(r => r.SetModels(models));
    }

    public void ShowMarks(IReadOnlyList<SceneMark> marks)
    {
        _marks = marks;
        Update(r => r.SetMarks(marks));
    }

    public void FocusOn(Bounds3 bounds)
    {
        _camera = _camera.Focus(bounds);
        _gl?.Invalidate();
    }

    public void ShowPicking(bool active) => _host.Cursor = active ? Cursors.Cross : Cursors.Default;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            var gl = new GuardedGLControl { Dock = DockStyle.Fill };
            _gl = gl;
            _host.Controls.Add(gl);
            _ = gl.Handle; // 立即建立 OpenGL context，失敗時才能在這裡處理。
            if (gl.CreationError is { } error)
            {
                Fail(error);
                return;
            }

            _gl.MakeCurrent();
            _renderer = new SceneRenderer();
            _renderer.SetVolume(_volume);
            _renderer.SetModels(_models);
            _renderer.SetMarks(_marks);
            Attach(_gl);
        }
        catch (Exception ex) // 驅動程式可能以任何形式失敗；一律顯示原因，讓其他功能繼續可用。
        {
            Fail(ex);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _renderer is not null)
        {
            _gl!.MakeCurrent();
            _renderer.Dispose();
            _renderer = null;
        }

        base.Dispose(disposing);
    }

    private void ShowAll() => FocusOn(_models.Aggregate(new Bounds3(default, new Vec3(_volume.X, _volume.Y, 0)), (b, m) => b.Union(m.Mesh.ComputeBounds())));

    private void Fail(Exception error)
    {
        Failure = error.Message;
        _renderer = null;
        _host.Controls.Clear();
        _gl?.Dispose();
        _gl = null;
        _host.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted,
            Text = $"這台電腦無法顯示 3D 畫面（需要支援 OpenGL 3.3 的顯示卡與驅動程式）。\n匯入、擺放、切片與 2D 預覽仍可正常使用。\n\n原因：{error.Message}",
        });
    }

    private void Update(Action<SceneRenderer> change)
    {
        if (_renderer is not null)
        {
            _gl!.MakeCurrent();
            change(_renderer);
            _gl.Invalidate();
        }
    }

    /// <summary>
    /// 建立 context 的例外發生在視窗訊息處理中，外層的 try 攔不到，會使整個程式中止，因此在這裡攔下並記錄。
    /// </summary>
    private sealed class GuardedGLControl()
        : GLControl(new GLControlSettings { APIVersion = new Version(3, 3), Profile = ContextProfile.Core, NumberOfSamples = 4 })
    {
        public Exception? CreationError { get; private set; }

        protected override void OnHandleCreated(EventArgs e)
        {
            try
            {
                base.OnHandleCreated(e);
            }
            catch (Exception ex)
            {
                CreationError = ex;
            }
        }
    }

    private void Attach(GLControl gl)
    {
        gl.Paint += (_, _) =>
        {
            if (_renderer is not null && gl.ClientSize is { Width: > 0, Height: > 0 })
            {
                gl.MakeCurrent();
                _renderer.Draw(_camera, gl.ClientSize);
                gl.SwapBuffers();
            }
        };
        gl.Resize += (_, _) => gl.Invalidate();
        gl.MouseDown += (_, e) => _pressed = _last = e.Location;
        gl.MouseMove += (_, e) =>
        {
            int dx = e.X - _last.X, dy = e.Y - _last.Y;
            if (e.Button == MouseButtons.None || (dx == 0 && dy == 0) || IsClick(e.Location))
            {
                return;
            }

            _camera = e.Button == MouseButtons.Left ? _camera.Orbit(-dx * 0.4, dy * 0.4) : _camera.Pan(dx, dy, gl.ClientSize.Height);
            _last = e.Location;
            gl.Invalidate();
        };
        gl.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && _last == _pressed)
            {
                Clicked?.Invoke(_camera.Position, _camera.RayThrough(e.X + 0.5, e.Y + 0.5, gl.ClientSize.Width, gl.ClientSize.Height));
            }
        };
        gl.MouseWheel += (_, e) =>
        {
            _camera = _camera.Zoom(Math.Pow(0.88, e.Delta / 120.0));
            gl.Invalidate();
        };

        // 尚未移動超過容許範圍時仍視為點擊，避免手抖變成旋轉。
        bool IsClick(Point p) => _last == _pressed && Math.Abs(p.X - _pressed.X) + Math.Abs(p.Y - _pressed.Y) < ClickTolerance;
    }
}
