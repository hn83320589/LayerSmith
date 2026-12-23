namespace LayerSmith.Core.Geometry;

/// <summary>割耳法三角化，支援凹多邊形（不含孔洞）。</summary>
public static class PolygonTriangulator
{
    /// <summary>三角化空間中的多邊形，保留原本的環繞方向。</summary>
    public static List<Triangle> Triangulate(IReadOnlyList<Vec3> polygon)
    {
        int n = polygon.Count;
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 3);
        if (n == 3)
        {
            return [new Triangle(0, 1, 2)];
        }

        // Newell 法求法向量，再投影到分量最大的軸平面。
        var normal = default(Vec3);
        for (int i = 0; i < n; i++)
        {
            normal += Vec3.Cross(polygon[i] - polygon[0], polygon[(i + 1) % n] - polygon[0]);
        }

        double ax = Math.Abs(normal.X), ay = Math.Abs(normal.Y), az = Math.Abs(normal.Z);
        Func<Vec3, (double X, double Y)> project =
            az >= ax && az >= ay ? (normal.Z >= 0 ? p => (p.X, p.Y) : p => (p.Y, p.X))
            : ax >= ay ? (normal.X >= 0 ? p => (p.Y, p.Z) : p => (p.Z, p.Y))
            : normal.Y >= 0 ? p => (p.Z, p.X) : p => (p.X, p.Z);
        return ClipEars(polygon.Select(project).ToArray());
    }

    private static List<Triangle> ClipEars((double X, double Y)[] p)
    {
        var remaining = Enumerable.Range(0, p.Length).ToList();
        var result = new List<Triangle>(p.Length - 2);
        while (remaining.Count > 3)
        {
            int ear = FindEar(p, remaining);
            int n = remaining.Count;
            result.Add(new Triangle(remaining[(ear + n - 1) % n], remaining[ear], remaining[(ear + 1) % n]));
            remaining.RemoveAt(ear);
        }

        result.Add(new Triangle(remaining[0], remaining[1], remaining[2]));
        return result;
    }

    private static int FindEar((double X, double Y)[] p, List<int> remaining)
    {
        int n = remaining.Count;
        int fallback = 0;
        double fallbackArea = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            var a = p[remaining[(i + n - 1) % n]];
            var b = p[remaining[i]];
            var c = p[remaining[(i + 1) % n]];
            double area = Cross(a, b, c);
            if (area > fallbackArea)
            {
                (fallback, fallbackArea) = (i, area);
            }

            if (area > 0 && !AnyPointInside(p, remaining, a, b, c))
            {
                return i;
            }
        }

        return fallback; // 自相交或退化的多邊形：取面積最大的角，仍保證產生 n − 2 個三角形。
    }

    private static bool AnyPointInside(
        (double X, double Y)[] p, List<int> remaining,
        (double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
    {
        foreach (int index in remaining)
        {
            var q = p[index];
            if (q == a || q == b || q == c)
            {
                continue;
            }

            if (Cross(a, b, q) >= 0 && Cross(b, c, q) >= 0 && Cross(c, a, q) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
}
