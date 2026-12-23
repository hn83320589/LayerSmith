using System.Globalization;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Planning;

namespace LayerSmith.Presenters;

/// <summary>逐層預覽：層數與層內進度。</summary>
public sealed class PreviewPresenter
{
    private readonly IPreviewView _view;
    private readonly Workspace _workspace;
    private int _layer;
    private double _progress = 1;

    public PreviewPresenter(IPreviewView view, Workspace workspace)
    {
        (_view, _workspace) = (view, workspace);
        view.LayerChanged += GoToLayer;
        view.ProgressChanged += progress =>
        {
            _progress = Math.Clamp(progress, 0, 1);
            Show();
        };
        workspace.PreviewChanged += Load;
        Load();
    }

    public void GoToLayer(int layer)
    {
        if (_workspace.Preview is { } content)
        {
            _layer = Math.Clamp(layer, 0, content.Plan.Layers.Count - 1);
            _progress = 1;
            Show();
        }
    }

    /// <summary>計算層內進度：依擠出長度的比例決定畫到哪裡。</summary>
    public static LayerCut CutAt(PlannedLayer layer, double fraction)
    {
        double remaining = layer.Paths.Sum(p => p.LengthMm) * fraction;
        for (int i = 0; i < layer.Paths.Count; i++)
        {
            var points = layer.Paths[i].Points;
            double length = layer.Paths[i].LengthMm;
            if (remaining >= length)
            {
                remaining -= length;
                continue;
            }

            for (int s = 1; s < points.Length; s++)
            {
                double step = points[s - 1].DistanceTo(points[s]);
                if (remaining < step)
                {
                    double t = remaining / step;
                    return new LayerCut(i, s - 1, new GridPoint(Blend(points[s - 1].X, points[s].X, t), Blend(points[s - 1].Y, points[s].Y, t)));
                }

                remaining -= step;
            }
        }

        return new LayerCut(layer.Paths.Count, 0, layer.Paths.Count > 0 ? layer.Paths[^1].Points[^1] : default);

        static int Blend(int a, int b, double t) => (int)Math.Round(a + ((double)b - a) * t);
    }

    private void Load()
    {
        if (_workspace.Preview is not { Plan.Layers.Count: > 0 } content)
        {
            _view.ShowEmpty();
            return;
        }

        (_layer, _progress) = (0, 1);
        _view.ShowPlan(content.Plan.Layers.Count, _workspace.Volume, PlanExtent.Of(content.Plan));
        Show();
    }

    private void Show()
    {
        if (_workspace.Preview is not { } content)
        {
            return;
        }

        var layer = content.Plan.Layers[_layer];
        var paths = content.Outcome?.Toolpaths[_layer];
        double width = (content.Outcome?.Request.Settings ?? _workspace.Library.Settings).LineWidth;
        LayerCut? cut = _progress >= 1 ? null : CutAt(layer, _progress);
        _view.ShowSliders(_layer, _progress);
        _view.ShowLayer(
            new LayerView(layer, width, cut, Outline(paths?.Thin?.Region),
                [.. Outline(paths?.Unsupported?.Region), .. Outline(paths?.Ignored?.Region)]),
            string.Create(CultureInfo.InvariantCulture,
                $"第 {layer.Index} 層（共 {content.Plan.Layers.Count} 層）  高度 {layer.Z / GridPoint.UnitsPerMm:0.00} mm  進度 {_progress * 100:0}%"));
    }

    private static GridPoint[][] Outline(Region? region)
    {
        const double scale = GridPoint.UnitsPerMm / Region.UnitsPerMm;
        return region is null
            ? []
            : [.. region.Rings.Select(r => r.Select(p => new GridPoint((int)Math.Round(p.X * scale), (int)Math.Round(p.Y * scale))).ToArray())];
    }
}
