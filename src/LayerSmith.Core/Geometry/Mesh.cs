namespace LayerSmith.Core.Geometry;

/// <summary>三個頂點編號；從外側看為逆時針。</summary>
public readonly record struct Triangle(int A, int B, int C)
{
    public Triangle Flipped() => new(A, C, B);
}

/// <summary>索引式三角網格。建立後視為唯讀。</summary>
public sealed class Mesh(Vec3[] vertices, Triangle[] triangles)
{
    public Vec3[] Vertices { get; } = vertices;
    public Triangle[] Triangles { get; } = triangles;

    public Bounds3 ComputeBounds()
    {
        var bounds = Bounds3.Empty;
        foreach (var t in Triangles)
        {
            bounds = bounds.Include(Vertices[t.A]).Include(Vertices[t.B]).Include(Vertices[t.C]);
        }

        return bounds;
    }

    public double SignedVolume() => SignedVolume(Vertices, Triangles);

    /// <summary>有號體積。以第一個頂點為原點，避免遠離原點時損失精度。</summary>
    public static double SignedVolume(Vec3[] vertices, IEnumerable<Triangle> triangles)
    {
        double sum = 0;
        Vec3? origin = null;
        foreach (var t in triangles)
        {
            var o = origin ??= vertices[t.A];
            sum += Vec3.Dot(vertices[t.A] - o, Vec3.Cross(vertices[t.B] - o, vertices[t.C] - o));
        }

        return sum / 6;
    }

    public Vec3 NormalOf(int triangle)
    {
        var t = Triangles[triangle];
        return Vec3.Cross(Vertices[t.B] - Vertices[t.A], Vertices[t.C] - Vertices[t.A]).Normalized();
    }

    public Mesh Map(Func<Vec3, Vec3> transform) => new(Array.ConvertAll(Vertices, v => transform(v)), Triangles);
}
