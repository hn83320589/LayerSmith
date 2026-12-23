using LayerSmith.Core.Geometry;
using LayerSmith.Samples;

namespace LayerSmith.Tests.Support;

/// <summary>隨機封閉模型。所有形狀都是封閉、面朝外、不自相交。</summary>
public static class RandomShapes
{
    public static double Range(this Random random, double min, double max) => min + (max - min) * random.NextDouble();

    /// <summary>任取一種形狀，並隨機旋轉後放到底板上。</summary>
    public static Mesh Solid(Random random)
    {
        var mesh = random.Next(3) switch
        {
            0 => Blob(random),
            1 => RandomPrism(random),
            _ => ModelFactory.Box(default, new Vec3(random.Range(2, 40), random.Range(2, 40), random.Range(2, 40))),
        };
        return OnBed(Rotate(mesh, random), random);
    }

    public static Mesh Blob(Random random, double minRadius = 5, double maxRadius = 20)
    {
        double r = random.Range(minRadius, maxRadius);
        int waves = random.Next(2, 6);
        double amplitude = random.Range(0, 0.3), phase = random.Range(0, 6), squash = random.Range(-0.2, 0.2);
        return ModelFactory.Globe(default, random.Next(6, 40), random.Next(4, 24), (azimuth, polar) =>
            r * (1 + amplitude * Math.Sin(polar) * Math.Sin(polar) * Math.Sin(waves * azimuth + phase) + squash * Math.Cos(polar)));
    }

    public static Mesh RandomPrism(Random random)
    {
        int n = random.Next(3, 12);
        var profile = Enumerable.Range(0, n).Select(i =>
        {
            double angle = 2 * Math.PI * (i + random.Range(0, 0.6)) / n, r = random.Range(4, 20);
            return (r * Math.Cos(angle), r * Math.Sin(angle));
        }).ToArray();
        return ModelFactory.Prism(profile, 0, random.Range(2, 30));
    }

    /// <summary>星形外殼加上按比例縮小的空腔。</summary>
    public static Mesh BlobWithCavity(Random random)
    {
        var outer = Blob(random);
        double scale = random.Range(0.2, 0.6);
        return OnBed(Rotate(ModelFactory.Combine(outer, ModelFactory.Inverted(outer.Map(v => v * scale))), random), random);
    }

    public static Mesh Rotate(Mesh mesh, Random random)
    {
        var axis = new Vec3(random.Range(-1, 1), random.Range(-1, 1), random.Range(-1, 1)).Normalized();
        double angle = random.Range(0, 2 * Math.PI), c = Math.Cos(angle), s = Math.Sin(angle);
        return mesh.Map(v => v * c + Vec3.Cross(axis, v) * s + axis * (Vec3.Dot(axis, v) * (1 - c)));
    }

    public static Mesh OnBed(Mesh mesh, Random random)
    {
        var min = mesh.ComputeBounds().Min;
        var offset = new Vec3(random.Range(5, 100) - min.X, random.Range(5, 100) - min.Y, -min.Z);
        return mesh.Map(v => v + offset);
    }

    /// <summary>隨機翻轉部分三角形；機率也隨機，可能翻轉大多數。</summary>
    public static Mesh FlipSome(Mesh mesh, Random random)
    {
        double probability = random.NextDouble();
        return new Mesh(mesh.Vertices, Array.ConvertAll(mesh.Triangles, t => random.NextDouble() < probability ? t.Flipped() : t));
    }

    /// <summary>拆成彼此不共用頂點的三角形，等同 STL 讀入的狀態。</summary>
    public static Mesh Explode(Mesh mesh) => new(
        mesh.Triangles.SelectMany(t => new[] { mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C] }).ToArray(),
        mesh.Triangles.Select((_, i) => new Triangle(i * 3, i * 3 + 1, i * 3 + 2)).ToArray());
}
