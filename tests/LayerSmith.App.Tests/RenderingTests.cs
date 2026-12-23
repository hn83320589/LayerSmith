using System.Diagnostics;
using System.Drawing;
using LayerSmith.App.Rendering;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Toolpaths;
using LayerSmith.Presenters;
using LayerSmith.Samples;

namespace LayerSmith.App.Tests;

public class RenderingTests
{
    private static readonly BuildVolume Volume = new(220, 220, 250);
    private static readonly Size CanvasSize = new(1000, 750);

    [Fact]
    public void Layer_IsDrawnInTheColorOfEachKind()
    {
        var layer = Slice(ModelFactory.Cube(20)).Plan.Layers[50];
        using var bitmap = Draw(new LayerView(layer, 0.45, null, [], []), new Viewport(110, 110, 30));
        // 外牆中心線在邊緣內側 0.225 mm，內牆在 0.675 mm。
        Assert.Equal(Theme.ColorOf(PathKind.OuterWall).ToArgb(), At(100.225, 111.05));
        Assert.Equal(Theme.ColorOf(PathKind.InnerWall).ToArgb(), At(100.675, 111.05));
        Assert.Equal(Theme.Bed.ToArgb(), At(97.5, 111.55));

        int At(double x, double y)
        {
            var p = new Viewport(110, 110, 30).ToScreen(x, y, CanvasSize);
            return bitmap.GetPixel((int)p.X, (int)p.Y).ToArgb();
        }
    }

    [Fact]
    public void PartialLayer_FadesTheRemainingPaths()
    {
        var layer = Slice(ModelFactory.Cube(20)).Plan.Layers[50];
        var viewport = new Viewport(110, 110, 30);
        using var full = Draw(new LayerView(layer, 0.45, null, [], []), viewport);
        using var start = Draw(new LayerView(layer, 0.45, PreviewPresenter.CutAt(layer, 0), [], []), viewport);
        using var end = Draw(new LayerView(layer, 0.45, PreviewPresenter.CutAt(layer, 1), [], []), viewport);
        int outer = Theme.ColorOf(PathKind.OuterWall).ToArgb();
        Assert.Equal(0, Count(start, outer));
        Assert.True(Count(full, outer) > 1000);
        Assert.InRange(Count(end, outer), Count(full, outer) * 0.98, Count(full, outer) * 1.02);
    }

    [Fact]
    public void ZoomAt_KeepsThePointUnderTheCursor()
    {
        var before = new Viewport(110, 90, 3);
        var after = before.ZoomAt(new Point(700, 200), 1.7, CanvasSize);
        double x = 110 + (700 - 500) / 3.0, y = 90 + (375 - 200) / 3.0;
        var p = after.ToScreen(x, y, CanvasSize);
        Assert.Equal(700, p.X, 1);
        Assert.Equal(200, p.Y, 1);
    }

    /// <summary>標準 22：切換預覽層不超過 50 毫秒，含 Presenter 計算與實際繪製。</summary>
    [Fact]
    [Trait("Category", "Performance")]
    public void SwitchingLayersOfTheLargeModel_TakesAtMost50Milliseconds()
    {
        var plan = Slice(ModelFactory.Large()).Plan;
        using var target = new Bitmap(CanvasSize.Width, CanvasSize.Height);
        using var g = Graphics.FromImage(target);
        using var renderer = new LayerRenderer();
        var fit = Viewport.Fit(new PlanExtent(0, 0, Volume.X, Volume.Y), CanvasSize);
        Render(plan.Layers[0], fit); // 第一次包含 JIT 編譯，不代表使用時的速度。
        foreach (var (name, viewport) in new[] { ("全景", fit), ("放大", new Viewport(110, 110, 9)) })
        {
            var times = new List<double>();
            for (int i = 1; i < plan.Layers.Count; i += 5)
            {
                var watch = Stopwatch.StartNew();
                Render(plan.Layers[i], viewport);
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            times.Sort();
            TestContext.Current.TestOutputHelper!.WriteLine($"{name}：中位數 {times[times.Count / 2]:F1} ms，最慢 {times[^1]:F1} ms");
            Assert.True(times[^1] <= 50, $"{name}：中位數 {times[times.Count / 2]:F1} ms，最慢 {times[^1]:F1} ms");
        }

        void Render(PlannedLayer layer, Viewport viewport)
        {
            renderer.Draw(g, new LayerView(layer, 0.45, null, [], []), viewport, CanvasSize, Volume);
            g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        }
    }

    private static Bitmap Draw(LayerView view, Viewport viewport)
    {
        var bitmap = new Bitmap(CanvasSize.Width, CanvasSize.Height);
        using var g = Graphics.FromImage(bitmap);
        using var renderer = new LayerRenderer();
        renderer.Draw(g, view, viewport, CanvasSize, Volume);
        return bitmap;
    }

    private static int Count(Bitmap bitmap, int color)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                count += bitmap.GetPixel(x, y).ToArgb() == color ? 1 : 0;
            }
        }

        return count;
    }

    private static SliceOutcome Slice(LayerSmith.Core.Geometry.Mesh mesh)
    {
        var model = MeshRepairer.Repair(mesh);
        var placed = model with { Mesh = new ModelPlacement(110, 110).Apply(model.Mesh) };
        return SliceJob.Run(new SliceRequest([placed], new PrintSettings(), new PrinterProfile(), new MaterialProfile()));
    }
}
