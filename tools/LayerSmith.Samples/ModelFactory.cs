using LayerSmith.Core.Geometry;

namespace LayerSmith.Samples;

/// <summary>以程式產生的模型，供範例檔與測試共用。</summary>
public static class ModelFactory
{
    public static Mesh Box(Vec3 min, Vec3 max)
    {
        var v = new Vec3[8];
        for (int i = 0; i < 8; i++)
        {
            v[i] = new Vec3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        }

        return new Mesh(v,
        [
            new(0, 2, 3), new(0, 3, 1), // 底
            new(4, 5, 7), new(4, 7, 6), // 頂
            new(0, 1, 5), new(0, 5, 4), // 前
            new(2, 6, 7), new(2, 7, 3), // 後
            new(0, 4, 6), new(0, 6, 2), // 左
            new(1, 3, 7), new(1, 7, 5), // 右
        ]);
    }

    public static Mesh Cube(double size) => Box(default, new Vec3(size, size, size));

    /// <summary>經緯球；radius 可隨方向變化，產生星形的封閉曲面。</summary>
    public static Mesh Globe(Vec3 center, int segments, int rings, Func<double, double, double> radius)
    {
        var vertices = new List<Vec3>(segments * (rings - 1) + 2) { center + new Vec3(0, 0, -radius(0, Math.PI)) };
        for (int r = 1; r < rings; r++)
        {
            double polar = Math.PI * (1 - (double)r / rings);
            for (int s = 0; s < segments; s++)
            {
                double azimuth = 2 * Math.PI * s / segments;
                double d = radius(azimuth, polar);
                vertices.Add(center + new Vec3(
                    d * Math.Sin(polar) * Math.Cos(azimuth), d * Math.Sin(polar) * Math.Sin(azimuth), d * Math.Cos(polar)));
            }
        }

        vertices.Add(center + new Vec3(0, 0, radius(0, 0)));
        var triangles = new List<Triangle>(2 * segments * (rings - 1));
        int top = vertices.Count - 1;
        int At(int ring, int segment) => 1 + (ring - 1) * segments + segment % segments;
        for (int s = 0; s < segments; s++)
        {
            triangles.Add(new Triangle(0, At(1, s + 1), At(1, s)));
            for (int r = 1; r < rings - 1; r++)
            {
                triangles.Add(new Triangle(At(r, s), At(r, s + 1), At(r + 1, s + 1)));
                triangles.Add(new Triangle(At(r, s), At(r + 1, s + 1), At(r + 1, s)));
            }

            triangles.Add(new Triangle(At(rings - 1, s), At(rings - 1, s + 1), top));
        }

        return new Mesh([.. vertices], [.. triangles]);
    }

    public static Mesh Sphere(double radius, int segments = 96, int rings = 48) =>
        Globe(new Vec3(radius, radius, radius), segments, rings, (_, _) => radius);

    /// <summary>把 XZ 平面上的輪廓沿 Y 軸拉伸。輪廓在 X 向右、Z 向上的視角中為逆時針。</summary>
    public static Mesh Prism(IReadOnlyList<(double X, double Z)> profile, double y0, double y1)
    {
        int n = profile.Count;
        var vertices = profile.Select(p => new Vec3(p.X, y0, p.Z))
            .Concat(profile.Select(p => new Vec3(p.X, y1, p.Z))).ToArray();
        var triangles = new List<Triangle>();
        foreach (var t in PolygonTriangulator.Triangulate(vertices[..n]))
        {
            triangles.Add(t);
            triangles.Add(new Triangle(t.A + n, t.C + n, t.B + n));
        }

        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            triangles.Add(new Triangle(i, i + n, j + n));
            triangles.Add(new Triangle(i, j + n, j));
        }

        return new Mesh(vertices, [.. triangles]);
    }

    public static Mesh Combine(params ReadOnlySpan<Mesh> meshes)
    {
        var vertices = new List<Vec3>();
        var triangles = new List<Triangle>();
        foreach (var mesh in meshes)
        {
            int offset = vertices.Count;
            vertices.AddRange(mesh.Vertices);
            triangles.AddRange(mesh.Triangles.Select(t => new Triangle(t.A + offset, t.B + offset, t.C + offset)));
        }

        return new Mesh([.. vertices], [.. triangles]);
    }

    public static Mesh Inverted(Mesh mesh) => new(mesh.Vertices, Array.ConvertAll(mesh.Triangles, t => t.Flipped()));

    public static Mesh HollowCube() =>
        Combine(Cube(20), Inverted(Box(new Vec3(5, 5, 5), new Vec3(15, 15, 15))));

    public static Mesh Stairs() => Prism(
        [(0, 0), (40, 0), (40, 5), (30, 5), (30, 10), (20, 10), (20, 15), (10, 15), (10, 20), (0, 20)], 0, 20);

    /// <summary>單側向外傾斜的稜柱；角度由垂直方向量起。</summary>
    public static Mesh Overhang(double degreesFromVertical, double height = 15)
    {
        double reach = height * Math.Tan(degreesFromVertical * Math.PI / 180);
        return Prism([(0, 0), (15, 0), (15 + reach, height), (0, height)], 0, 20);
    }

    /// <summary>底座上立著 0.3 mm 的薄片，小於線寬 0.45。</summary>
    public static Mesh ThinWall() =>
        Combine(Box(default, new Vec3(30, 10, 2)), Box(new Vec3(5, 4.85, 1), new Vec3(25, 5.15, 12)));

    public static Mesh OverlappingShells() =>
        Combine(Box(default, new Vec3(20, 20, 10)), Box(new Vec3(10, 10, 0), new Vec3(30, 30, 10)));

    public static Mesh CubeWithHole()
    {
        var cube = Cube(20);
        return new Mesh(cube.Vertices, cube.Triangles[..2].Concat(cube.Triangles[4..]).ToArray());
    }

    /// <summary>球體側面切掉一塊，開口超過 100 條邊，無法自動補面。</summary>
    public static Mesh SphereWithLargeHole()
    {
        var sphere = Sphere(10, 200, 100);
        return new Mesh(sphere.Vertices, sphere.Triangles.Where(t =>
            Math.Max(sphere.Vertices[t.A].X, Math.Max(sphere.Vertices[t.B].X, sphere.Vertices[t.C].X)) < 16).ToArray());
    }

    public static Mesh PartlyFlipped()
    {
        var sphere = Sphere(10, 32, 16);
        return new Mesh(sphere.Vertices, sphere.Triangles.Select((t, i) => i % 5 == 0 ? t.Flipped() : t).ToArray());
    }

    public static Mesh TCantilever() => Prism(
        [(15, 0), (25, 0), (25, 20), (40, 20), (40, 25), (0, 25), (0, 20), (15, 20)], 0, 15);

    public static Mesh Islands()
    {
        var parts = new List<Mesh> { Box(default, new Vec3(50, 50, 2)) };
        for (int i = 0; i < 9; i++)
        {
            double x = 5 + i % 3 * 16, y = 5 + i / 3 * 16;
            parts.Add(Box(new Vec3(x, y, 1), new Vec3(x + 8, y + 8, 6 + i)));
        }

        return Combine([.. parts]);
    }

    /// <summary>500,000 個三角形、高 100.1 mm；首層 0.3、層高 0.2 時恰為 500 層。</summary>
    public static Mesh Large()
    {
        var bumpy = Globe(default, 500, 501, (azimuth, polar) =>
            50 + 2.5 * Math.Sin(6 * azimuth) * Math.Pow(Math.Sin(polar), 3) * Math.Cos(4 * polar));
        var bounds = bumpy.ComputeBounds();
        double scale = 100.1 / bounds.Size.Z;
        return bumpy.Map(v => (v - bounds.Min) * scale);
    }
}
