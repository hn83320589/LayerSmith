using System.Drawing.Drawing2D;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Toolpaths;
using LayerSmith.Presenters;

namespace LayerSmith.App.Rendering;

/// <summary>底板座標與畫面像素的對應；畫面 Y 軸向下，因此需要翻轉。</summary>
internal readonly record struct Viewport(double CenterXMm, double CenterYMm, double PixelsPerMm)
{
    private const double MarginMm = 5;

    public static Viewport Fit(PlanExtent e, Size size) => new(
        (e.MinX + e.MaxX) / 2, (e.MinY + e.MaxY) / 2,
        Math.Clamp(Math.Min(size.Width / (e.MaxX - e.MinX + 2 * MarginMm), size.Height / (e.MaxY - e.MinY + 2 * MarginMm)), 0.1, 400));

    public PointF ToScreen(double xMm, double yMm, Size size) =>
        new((float)(size.Width / 2.0 + (xMm - CenterXMm) * PixelsPerMm), (float)(size.Height / 2.0 - (yMm - CenterYMm) * PixelsPerMm));

    /// <summary>以游標處為中心縮放。</summary>
    public Viewport ZoomAt(Point cursor, double factor, Size size)
    {
        double scale = Math.Clamp(PixelsPerMm * factor, 0.1, 400);
        double dx = cursor.X - size.Width / 2.0, dy = size.Height / 2.0 - cursor.Y;
        return new Viewport(CenterXMm + dx / PixelsPerMm - dx / scale, CenterYMm + dy / PixelsPerMm - dy / scale, scale);
    }

    public Viewport Pan(int dx, int dy) => this with { CenterXMm = CenterXMm - dx / PixelsPerMm, CenterYMm = CenterYMm + dy / PixelsPerMm };
}

/// <summary>
/// 以 GDI+ 繪製一層。整層的完整圖與淡色底圖各快取一張，拖曳層內進度時只重畫已完成的部分。
/// </summary>
internal sealed class LayerRenderer : IDisposable
{
    private Bitmap? _full;
    private Bitmap? _faded;
    private (PlannedLayer Layer, Viewport Viewport, Size Size)? _cachedFor;

    public void Draw(Graphics target, LayerView view, Viewport viewport, Size size, BuildVolume volume)
    {
        if (_cachedFor != (view.Layer, viewport, size))
        {
            DropCache();
            _cachedFor = (view.Layer, viewport, size);
        }

        if (view.Cut is not { } cut)
        {
            target.DrawImageUnscaled(_full ??= Paint(view, viewport, size, volume, fade: false), 0, 0);
            return;
        }

        target.DrawImageUnscaled(_faded ??= Paint(view, viewport, size, volume, fade: true), 0, 0);
        target.SmoothingMode = SmoothingMode.AntiAlias;
        DrawPaths(target, view.Layer.Paths.Take(cut.CompletePaths), view.LineWidthMm, viewport, size, fade: false);
        if (cut.CompletePaths < view.Layer.Paths.Count)
        {
            var current = view.Layer.Paths[cut.CompletePaths];
            var partial = current with { Points = [.. current.Points[..(cut.Segments + 1)], cut.Head] };
            DrawPaths(target, [partial], view.LineWidthMm, viewport, size, fade: false);
        }

        var head = viewport.ToScreen(cut.Head.XMm, cut.Head.YMm, size);
        target.FillEllipse(Brushes.Black, head.X - 4, head.Y - 4, 8, 8);
        target.DrawEllipse(Pens.White, head.X - 4, head.Y - 4, 8, 8);
    }

    public void Dispose() => DropCache();

    private void DropCache()
    {
        _full?.Dispose();
        _faded?.Dispose();
        (_full, _faded, _cachedFor) = (null, null, null);
    }

    private static Bitmap Paint(LayerView view, Viewport viewport, Size size, BuildVolume volume, bool fade)
    {
        var bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        DrawBed(g, viewport, size, volume);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawPaths(g, view.Layer.Paths, view.LineWidthMm, viewport, size, fade);
        FillAreas(g, view.ThinAreas, Theme.ThinArea, viewport, size);
        FillAreas(g, view.UnsupportedAreas, Theme.UnsupportedArea, viewport, size);
        return bitmap;
    }

    private static void DrawBed(Graphics g, Viewport viewport, Size size, BuildVolume volume)
    {
        g.Clear(Theme.Canvas);
        PointF a = viewport.ToScreen(0, volume.Y, size), b = viewport.ToScreen(volume.X, 0, size);
        using var bed = new SolidBrush(Theme.Bed);
        g.FillRectangle(bed, a.X, a.Y, b.X - a.X, b.Y - a.Y);
        using var grid = new Pen(Theme.Grid);
        double step = viewport.PixelsPerMm > 20 ? 1 : 10;
        for (double x = 0; x <= volume.X; x += step)
        {
            float px = viewport.ToScreen(x, 0, size).X;
            g.DrawLine(grid, px, a.Y, px, b.Y);
        }

        for (double y = 0; y <= volume.Y; y += step)
        {
            float py = viewport.ToScreen(0, y, size).Y;
            g.DrawLine(grid, a.X, py, b.X, py);
        }

        using var edge = new Pen(Theme.BedEdge);
        g.DrawRectangle(edge, a.X, a.Y, b.X - a.X, b.Y - a.Y);
    }

    /// <summary>同種類的路徑合併成一次繪製，外牆最後畫，才不會被填充蓋住。</summary>
    private static void DrawPaths(Graphics g, IEnumerable<PlannedPath> paths, double widthMm, Viewport viewport, Size size, bool fade)
    {
        float width = (float)Math.Max(1, widthMm * viewport.PixelsPerMm * 0.9); // 略窄於線寬，相鄰路徑之間才看得出分界。
        foreach (var group in paths.GroupBy(p => p.Kind).OrderByDescending(p => p.Key))
        {
            using var shape = new GraphicsPath();
            foreach (var path in group)
            {
                AddPath(shape, path, viewport, size);
            }

            var color = Theme.ColorOf(group.Key);
            using var pen = new Pen(fade ? Color.FromArgb(45, color) : color, width) { LineJoin = width > 2 ? LineJoin.Round : LineJoin.Bevel };
            g.DrawPath(pen, shape);
        }
    }

    private static void AddPath(GraphicsPath shape, PlannedPath path, Viewport viewport, Size size)
    {
        var points = new List<PointF>(path.Points.Length);
        foreach (var p in path.Points)
        {
            var screen = viewport.ToScreen(p.XMm, p.YMm, size);
            if (points.Count == 0 || Math.Abs(points[^1].X - screen.X) + Math.Abs(points[^1].Y - screen.Y) >= 0.3f)
            {
                points.Add(screen); // 小於三分之一像素的細節看不見，略過可大幅減少繪製量。
            }
        }

        if (points.Count == 1)
        {
            points.Add(points[0] with { X = points[0].X + 0.3f });
        }

        shape.StartFigure();
        if (path.IsClosed && points.Count > 2)
        {
            shape.AddPolygon(points.ToArray());
        }
        else
        {
            shape.AddLines(points.ToArray());
        }
    }

    private static void FillAreas(Graphics g, IReadOnlyList<GridPoint[]> rings, Color color, Viewport viewport, Size size)
    {
        if (rings.Count == 0)
        {
            return;
        }

        using var shape = new GraphicsPath(FillMode.Alternate);
        foreach (var ring in rings.Where(r => r.Length > 2))
        {
            shape.AddPolygon(Array.ConvertAll(ring, p => viewport.ToScreen(p.XMm, p.YMm, size)));
        }

        using var brush = new SolidBrush(color);
        using var outline = new Pen(Color.FromArgb(255, color), 1.5f); // 薄壁可能不到一個像素寬，外框確保看得見。
        g.FillPath(brush, shape);
        g.DrawPath(outline, shape);
    }
}
