namespace LayerSmith.Core.Geometry;

/// <summary>封閉曲面之間的包含與重疊判斷。</summary>
public static class SolidQueries
{
    /// <summary>只有接觸、沒有重疊的曲面會因此錯開；重疊的曲面仍會相交，且避開邊對邊的特殊位置。</summary>
    private const double SeparationMm = 1e-4;

    /// <summary>點對曲面的環繞數：內部為 ±1，外部為 0。</summary>
    public static double WindingNumber(Vec3[] vertices, IEnumerable<Triangle> triangles, Vec3 point)
    {
        double sum = 0;
        foreach (var t in triangles)
        {
            Vec3 a = vertices[t.A] - point, b = vertices[t.B] - point, c = vertices[t.C] - point;
            double la = a.Length, lb = b.Length, lc = c.Length;
            double numerator = Vec3.Dot(a, Vec3.Cross(b, c));
            double denominator = la * lb * lc + Vec3.Dot(a, b) * lc + Vec3.Dot(b, c) * la + Vec3.Dot(c, a) * lb;
            sum += Math.Atan2(numerator, denominator);
        }

        return sum / (2 * Math.PI);
    }

    /// <summary>往自身中心微幅縮小，三軸比例刻意不同。</summary>
    public static Mesh Shrink(Mesh mesh)
    {
        var bounds = mesh.ComputeBounds();
        var center = bounds.Center;
        var size = bounds.Size;
        double sx = Factor(size.X, 1.0), sy = Factor(size.Y, 1.3), sz = Factor(size.Z, 0.7);
        return mesh.Map(v => new Vec3(
            center.X + (v.X - center.X) * sx, center.Y + (v.Y - center.Y) * sy, center.Z + (v.Z - center.Z) * sz));

        static double Factor(double extent, double weight) =>
            extent > 0 ? 1 - Math.Min(0.5, 2 * SeparationMm * weight / extent) : 1;
    }

    /// <summary>inner 是否完全位於 outer 之內，且兩者表面不相交。inner 須先以 <see cref="Shrink"/> 處理。</summary>
    public static bool ContainsWithoutCrossing(Mesh outer, TriangleBvh outerTree, Mesh shrunkInner, TriangleBvh innerTree) =>
        outerTree.Bounds.Contains(innerTree.Bounds)
        && Math.Abs(WindingNumber(outer.Vertices, outer.Triangles, AnyPoint(shrunkInner))) > 0.5
        && !outerTree.Crosses(innerTree);

    /// <summary>兩個實體是否有共同的內部空間。</summary>
    public static bool Overlaps(Mesh a, TriangleBvh aTree, Mesh b, TriangleBvh bTree) =>
        aTree.Bounds.Intersects(bTree.Bounds)
        && (aTree.Crosses(bTree)
            || Math.Abs(WindingNumber(a.Vertices, a.Triangles, AnyPoint(b))) > 0.5
            || Math.Abs(WindingNumber(b.Vertices, b.Triangles, AnyPoint(a))) > 0.5);

    private static Vec3 AnyPoint(Mesh mesh) => mesh.Vertices[mesh.Triangles[0].A];
}
