using Clipper2Lib;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Tests.Support;

/// <summary>測試用的平面幾何，直接逐邊計算，不使用多邊形函式庫的運算。</summary>
public static class PlaneGeometry
{
    /// <summary>點到輪廓的最短距離，以及最近點是否落在邊的內部（而非頂點）。</summary>
    public static (double Distance, bool OnEdgeInterior) DistanceTo(Region region, double x, double y)
    {
        double best = double.PositiveInfinity;
        bool interior = false;
        foreach (var ring in region.Rings)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                double ax = Region.ToMm(a.X), ay = Region.ToMm(a.Y), dx = Region.ToMm(b.X) - ax, dy = Region.ToMm(b.Y) - ay;
                double t = ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy);
                double clamped = Math.Clamp(t, 0, 1);
                double distance = Math.Sqrt(Math.Pow(x - ax - clamped * dx, 2) + Math.Pow(y - ay - clamped * dy, 2));
                if (distance < best - 1e-9)
                {
                    best = distance;
                    interior = t is > 1e-6 and < 1 - 1e-6;
                }
            }
        }

        return (best, interior);
    }

    /// <summary>奇偶規則的點包含判斷。</summary>
    public static bool Contains(Region region, double x, double y)
    {
        bool inside = false;
        foreach (var ring in region.Rings)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                double ay = Region.ToMm(a.Y), by = Region.ToMm(b.Y);
                if (ay > y != by > y && x < Region.ToMm(a.X) + (y - ay) / (by - ay) * Region.ToMm(b.X - a.X))
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    public static IEnumerable<(double X, double Y)> Sample(IReadOnlyList<Point64> points, bool closed, int perSegment)
    {
        int segments = closed ? points.Count : points.Count - 1;
        for (int i = 0; i < segments; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            for (int s = 0; s <= perSegment; s++)
            {
                double t = (double)s / perSegment;
                yield return (Region.ToMm(a.X) + t * Region.ToMm(b.X - a.X), Region.ToMm(a.Y) + t * Region.ToMm(b.Y - a.Y));
            }
        }
    }

    public static double LengthMm(IReadOnlyList<Point64> points, bool closed)
    {
        double sum = 0;
        for (int i = closed ? 0 : 1; i < points.Count; i++)
        {
            var a = points[i == 0 ? points.Count - 1 : i - 1];
            sum += Math.Sqrt(Math.Pow(Region.ToMm(points[i].X - a.X), 2) + Math.Pow(Region.ToMm(points[i].Y - a.Y), 2));
        }

        return sum;
    }

    /// <summary>隨機的平面區域：星形外框，可能帶一個孔洞與一座島嶼。</summary>
    public static Region RandomRegion(Random random)
    {
        double cx = random.Range(40, 120), cy = random.Range(40, 120), r = random.Range(12, 30);
        var region = Star(cx, cy, r, r * 1.4);
        if (random.Next(2) == 0)
        {
            region = region.Subtract(Star(cx, cy, r * 0.3, r * 0.5));
        }

        return region.Union(Star(cx + 90, cy, 4, 9));

        Region Star(double x, double y, double min, double max)
        {
            int n = random.Next(3, 24);
            double turn = random.Range(0, 6);
            return Region.FromPolygon(Enumerable.Range(0, n).Select(i =>
            {
                double angle = turn + 2 * Math.PI * i / n, d = random.Range(min, max);
                return (x + d * Math.Cos(angle), y + d * Math.Sin(angle));
            }).ToArray());
        }
    }
}
