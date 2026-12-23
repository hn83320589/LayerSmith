using Clipper2Lib;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;
using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Core.Planning;

/// <summary>把各層路徑量化、排序，並決定接縫與回抽。</summary>
public static class PrintPlanner
{
    private const int GridUnits = (int)(Region.UnitsPerMm / GridPoint.UnitsPerMm);

    /// <summary>optimizeOrder 為 false 時依產生順序列印，作為比較基準。</summary>
    public static PrintPlan Create(
        LayerInfo[] layers, IReadOnlyList<LayerToolpaths> toolpaths, PrintSettings settings, PrinterProfile printer,
        MaterialProfile material, bool optimizeOrder = true, ParallelOptions? options = null)
    {
        options ??= new ParallelOptions();
        var generated = new List<GridPath>[layers.Length];
        Parallel.For(0, layers.Length, options, i =>
            generated[i] = [.. toolpaths[i].Paths.Select(p => Quantize(p, settings.SeamAngle)).OfType<GridPath>()]);

        var ordered = generated;
        if (optimizeOrder)
        {
            ordered = new List<GridPath>[layers.Length];
            var position = default(GridPoint);
            for (int i = 0; i < layers.Length; i++)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                ordered[i] = PathOrderer.Order(generated[i], position);
                position = ordered[i].Count > 0 ? ordered[i][^1].End : position;
            }

            if (TotalTravel(ordered) > TotalTravel(generated))
            {
                ordered = generated; // 最近鄰偶爾會更差；保證不比產生順序長。
            }
        }

        var starts = new GridPoint[layers.Length];
        for (int i = 1; i < layers.Length; i++)
        {
            starts[i] = ordered[i - 1].Count > 0 ? ordered[i - 1][^1].End : starts[i - 1];
        }

        var planned = new PlannedLayer[layers.Length];
        Parallel.For(0, layers.Length, options, i =>
            planned[i] = PlanLayer(layers[i], ordered[i], starts[i], toolpaths[i].Contours, settings, printer, material));
        return new PrintPlan(planned, new MotionSettings(
            Feed(printer.TravelSpeed), Feed(printer.ZSpeed), Feed(printer.RetractSpeed), printer.RetractLength, printer.Acceleration));
    }

    /// <summary>每公釐路徑所需的線材長度。</summary>
    public static double FilamentPerMm(double lineWidth, double layerHeight, MaterialProfile material) =>
        lineWidth * layerHeight / (Math.PI * Math.Pow(material.FilamentDiameter / 2, 2)) * material.Flow;

    private static int Feed(double mmPerSecond) => Math.Max(1, (int)Math.Round(mmPerSecond * 60));

    private static PlannedLayer PlanLayer(
        LayerInfo layer, List<GridPath> paths, GridPoint position, Region contours,
        PrintSettings settings, PrinterProfile printer, MaterialProfile material)
    {
        double filamentPerMm = FilamentPerMm(settings.LineWidth, layer.Height, material);
        var planned = new PlannedPath[paths.Count];
        for (int i = 0; i < planned.Length; i++)
        {
            var path = paths[i];
            bool retract = printer.RetractLength > 0
                && position.DistanceTo(path.Start) > printer.RetractMinTravel
                && Crosses(contours, position, path.Start);
            var result = new PlannedPath(
                path.Kind, path.IsClosed ? [.. path.Points, path.Points[0]] : path.Points, Feed(SpeedOf(path.Kind, layer.Index, settings)), retract, 0);
            planned[i] = result with { FilamentMm = result.LengthMm * filamentPerMm };
            position = path.End;
        }

        return new PlannedLayer(layer.Index, (int)Math.Round(layer.Top * GridPoint.UnitsPerMm), planned);
    }

    private static double SpeedOf(PathKind kind, int layer, PrintSettings settings)
    {
        double speed = kind switch
        {
            PathKind.OuterWall => settings.OuterWallSpeed,
            PathKind.InnerWall => settings.InnerWallSpeed,
            PathKind.Solid => settings.SolidSpeed,
            PathKind.Infill => settings.InfillSpeed,
            PathKind.Support => settings.SupportSpeed,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "沒有對應的速度"),
        };
        return layer == 0 ? Math.Min(speed, settings.FirstLayerSpeed) : speed;
    }

    /// <summary>四捨五入到輸出精度並移除重複的點；整條縮成一點時傳回 null。</summary>
    private static GridPath? Quantize(Toolpath path, double seamAngle)
    {
        var points = new List<GridPoint>(path.Points.Length);
        foreach (var p in path.Points)
        {
            var q = new GridPoint(Round(p.X), Round(p.Y));
            if (points.Count == 0 || points[^1] != q)
            {
                points.Add(q);
            }
        }

        if (path.IsClosed)
        {
            while (points.Count > 1 && points[^1] == points[0])
            {
                points.RemoveAt(points.Count - 1);
            }
        }

        if (points.Count < (path.IsClosed ? 3 : 2))
        {
            return null;
        }

        return new GridPath(path.Kind, path.IsClosed, path.IsClosed ? RotateToSeam(points, seamAngle) : [.. points], path.Group);

        static int Round(long value) => checked((int)Math.Round((double)value / GridUnits));
    }

    /// <summary>從指定方向上最遠的頂點開始；同樣遠時取該方向右側的頂點。</summary>
    private static GridPoint[] RotateToSeam(List<GridPoint> ring, double seamAngle)
    {
        double dx = Math.Cos(seamAngle * Math.PI / 180), dy = Math.Sin(seamAngle * Math.PI / 180);
        int seam = 0;
        for (int i = 1; i < ring.Count; i++)
        {
            double ahead = (ring[i].X - ring[seam].X) * dx + (ring[i].Y - ring[seam].Y) * dy;
            double right = (ring[i].X - ring[seam].X) * dy - (ring[i].Y - ring[seam].Y) * dx;
            if (ahead > 1e-6 || (ahead > -1e-6 && right > 0))
            {
                seam = i;
            }
        }

        return [.. ring[seam..], .. ring[..seam]];
    }

    private static double TotalTravel(List<GridPath>[] layers)
    {
        double sum = 0;
        var position = default(GridPoint);
        foreach (var path in layers.SelectMany(l => l))
        {
            sum += position.DistanceTo(path.Start);
            position = path.End;
        }

        return sum;
    }

    /// <summary>直線空移是否穿越輪廓邊界。</summary>
    public static bool Crosses(Region contours, GridPoint from, GridPoint to)
    {
        double ax = (double)from.X * GridUnits, ay = (double)from.Y * GridUnits;
        double bx = (double)to.X * GridUnits, by = (double)to.Y * GridUnits;
        foreach (var ring in contours.Rings)
        {
            var p = ring[^1];
            bool pSide = Side(p);
            foreach (var q in ring)
            {
                bool qSide = Side(q);
                if (pSide != qSide)
                {
                    double ex = q.X - p.X, ey = q.Y - p.Y;
                    bool aSide = ex * (ay - p.Y) - ey * (ax - p.X) >= 0;
                    bool bSide = ex * (by - p.Y) - ey * (bx - p.X) >= 0;
                    if (aSide != bSide)
                    {
                        return true;
                    }
                }

                (p, pSide) = (q, qSide);
            }
        }

        return false;

        bool Side(Point64 c) => (bx - ax) * (c.Y - ay) - (by - ay) * (c.X - ax) >= 0;
    }
}
