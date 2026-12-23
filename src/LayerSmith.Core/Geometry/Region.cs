using Clipper2Lib;

namespace LayerSmith.Core.Geometry;

/// <summary>
/// 平面區域，可含孔洞與島嶼。座標為整數，1 單位 = 10⁻⁶ mm；外框逆時針、孔洞順時針。
/// 這是唯一接觸 Clipper2 運算的類別，只使用布林與偏移。
/// </summary>
public sealed class Region
{
    public const double UnitsPerMm = 1e6;

    /// <summary>直角接合的長度上限（倍數）；小於 60° 的尖角會被截平。</summary>
    private const double MiterLimit = 2;

    public static readonly Region Empty = new([]);

    private Bounds2? _bounds;

    private Region(Paths64 rings) => Rings = rings;

    public Paths64 Rings { get; }

    public bool IsEmpty => Rings.Count == 0;

    public double AreaMm2 => Clipper.Area(Rings) / (UnitsPerMm * UnitsPerMm);

    public Bounds2 Bounds => _bounds ??= Bounds2.Of(Rings);

    public static long ToUnits(double mm) => (long)Math.Round(mm * UnitsPerMm);

    public static double ToMm(long units) => units / UnitsPerMm;

    /// <summary>由有方向的封閉輪廓建立；環繞數大於 0 處為實體。</summary>
    public static Region FromContours(Paths64 contours) =>
        contours.Count == 0 ? Empty : new Region(Execute(ClipType.Union, contours, null, FillRule.Positive));

    /// <summary>以公釐座標建立單一多邊形，方向不拘。</summary>
    public static Region FromPolygon(params ReadOnlySpan<(double X, double Y)> points)
    {
        var path = new Path64(points.Length);
        foreach (var (x, y) in points)
        {
            path.Add(new Point64(ToUnits(x), ToUnits(y)));
        }

        return new Region(Execute(ClipType.Union, [path], null, FillRule.NonZero));
    }

    public static Region Rectangle(double x0, double y0, double x1, double y1) => FromPolygon((x0, y0), (x1, y0), (x1, y1), (x0, y1));

    public Region Union(Region other) =>
        IsEmpty ? other : other.IsEmpty ? this : Combine(ClipType.Union, other);

    public Region Intersect(Region other) =>
        IsEmpty || other.IsEmpty || !Bounds.Intersects(other.Bounds) ? Empty : Combine(ClipType.Intersection, other);

    public Region Subtract(Region other) =>
        IsEmpty || other.IsEmpty || !Bounds.Intersects(other.Bounds) ? this : Combine(ClipType.Difference, other);

    /// <summary>正值往外擴、負值往內縮，採直角接合。</summary>
    public Region Offset(double mm) =>
        IsEmpty || mm == 0
            ? this
            : new Region(Clipper.InflatePaths(Rings, mm * UnitsPerMm, JoinType.Miter, EndType.Polygon, MiterLimit));

    /// <summary>拆成互不相連的部分，每個部分含一個外框與其孔洞。</summary>
    public List<Region> Split()
    {
        if (Rings.Count <= 1)
        {
            return IsEmpty ? [] : [this];
        }

        var tree = new PolyTree64();
        Clipper.BooleanOp(ClipType.Union, Rings, null, tree, FillRule.NonZero);
        var parts = new List<Region>();
        Collect(tree, parts);
        return parts;
    }

    private static void Collect(PolyPath64 parent, List<Region> parts)
    {
        for (int i = 0; i < parent.Count; i++)
        {
            var outer = parent[i];
            var rings = new Paths64 { outer.Polygon! };
            for (int j = 0; j < outer.Count; j++)
            {
                rings.Add(outer[j].Polygon!);
                Collect(outer[j], parts);
            }

            parts.Add(new Region(rings));
        }
    }

    private Region Combine(ClipType operation, Region other) =>
        new(Execute(operation, Rings, other.Rings, FillRule.NonZero));

    private static Paths64 Execute(ClipType operation, Paths64 subject, Paths64? clip, FillRule fillRule)
    {
        var clipper = new Clipper64 { PreserveCollinear = false };
        clipper.AddSubject(subject);
        if (clip is not null)
        {
            clipper.AddClip(clip);
        }

        var solution = new Paths64();
        if (!clipper.Execute(operation, fillRule, solution))
        {
            throw new InvalidOperationException($"多邊形運算 {operation} 失敗。");
        }

        return solution;
    }
}

/// <summary>整數座標的平面包圍盒。</summary>
public readonly record struct Bounds2(long MinX, long MinY, long MaxX, long MaxY)
{
    public static Bounds2 Of(Paths64 rings)
    {
        long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
        foreach (var ring in rings)
        {
            foreach (var p in ring)
            {
                minX = Math.Min(minX, p.X);
                minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X);
                maxY = Math.Max(maxY, p.Y);
            }
        }

        return new Bounds2(minX, minY, maxX, maxY);
    }

    public bool Intersects(Bounds2 o) => MinX <= o.MaxX && MaxX >= o.MinX && MinY <= o.MaxY && MaxY >= o.MinY;
}
