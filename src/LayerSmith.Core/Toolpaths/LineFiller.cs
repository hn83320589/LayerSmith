using Clipper2Lib;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Toolpaths;

/// <summary>以等距平行線填滿區域。線的位置以底板原點為基準，因此各層會對齊。</summary>
public static class LineFiller
{
    /// <summary>傳回線段（每兩點一段）。angleDegrees 為線的方向。</summary>
    public static List<(Point64 From, Point64 To)> Fill(Region region, double spacingMm, double angleDegrees)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacingMm);
        var lines = new List<(Point64, Point64)>();
        if (region.IsEmpty)
        {
            return lines;
        }

        double angle = angleDegrees * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double spacing = spacingMm * Region.UnitsPerMm;

        // 轉到線的座標系：u 沿著線，v 垂直於線。每條邊與 v = k × 間距 求交。
        var hits = new List<(long Line, double U)>();
        foreach (var ring in region.Rings)
        {
            var previous = Rotate(ring[^1]);
            foreach (var point in ring)
            {
                var current = Rotate(point);
                var (low, high) = previous.V <= current.V ? (previous, current) : (current, previous);

                // 半開區間：恰好通過頂點時只由其中一條邊計入，交點數必為偶數。
                for (long k = (long)Math.Floor(low.V / spacing) + 1; k * spacing <= high.V; k++)
                {
                    double t = (k * spacing - low.V) / (high.V - low.V);
                    hits.Add((k, low.U + t * (high.U - low.U)));
                }

                previous = current;
            }
        }

        hits.Sort();
        for (int i = 0; i + 1 < hits.Count; i += 2)
        {
            double v = hits[i].Line * spacing;
            var from = Restore(hits[i].U, v);
            var to = Restore(hits[i + 1].U, v);
            if (from != to)
            {
                lines.Add((from, to));
            }
        }

        return lines;

        (double U, double V) Rotate(Point64 p) => (p.X * cos + p.Y * sin, p.Y * cos - p.X * sin);

        Point64 Restore(double u, double v) => new((long)Math.Round(u * cos - v * sin), (long)Math.Round(u * sin + v * cos));
    }
}
