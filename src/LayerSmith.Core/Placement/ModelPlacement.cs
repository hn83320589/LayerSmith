using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Placement;

/// <summary>
/// 模型在底板上的位置。X、Y 為包圍盒中心；高度永遠自動貼齊底板，避免懸空或沉入。
/// </summary>
public sealed record ModelPlacement(double X, double Y)
{
    public const double MinScale = 0.001;
    public const double MaxScale = 1000;

    private readonly double _scale = 1;

    public Rotation3 Rotation { get; init; } = Rotation3.Identity;

    public double Scale
    {
        get => _scale;
        init => _scale = value is >= MinScale and <= MaxScale
            ? value
            : throw new ArgumentOutOfRangeException(nameof(Scale), value, $"縮放倍率必須介於 {MinScale} 到 {MaxScale}。");
    }

    public ModelPlacement Rotate(Vec3 axis, double degrees) => this with { Rotation = Rotation.Then(Rotation3.About(axis, degrees)) };

    /// <summary>旋轉模型，使目前朝向 worldNormal 的面貼平底板。</summary>
    public ModelPlacement LayFlat(Vec3 worldNormal) => this with { Rotation = Rotation.Then(Rotation3.FaceDown(worldNormal)) };

    /// <summary>計算此模型由原始座標到底板座標的變換。</summary>
    public PlacementTransform TransformOf(Mesh mesh)
    {
        var turned = new PlacementTransform(Rotation, Scale, default);
        var bounds = Bounds3.Empty;
        foreach (var t in mesh.Triangles)
        {
            bounds = bounds.Include(turned.Apply(mesh.Vertices[t.A])).Include(turned.Apply(mesh.Vertices[t.B])).Include(turned.Apply(mesh.Vertices[t.C]));
        }

        return turned with { Offset = new Vec3(X - bounds.Center.X, Y - bounds.Center.Y, -bounds.Min.Z) };
    }

    public Mesh Apply(Mesh mesh)
    {
        var transform = TransformOf(mesh);
        return mesh.Map(transform.Apply);
    }
}

/// <summary>旋轉、等比縮放、平移，依此順序套用。</summary>
public readonly record struct PlacementTransform(Rotation3 Rotation, double Scale, Vec3 Offset)
{
    public Vec3 Apply(Vec3 local) => Rotation.Apply(local) * Scale + Offset;

    public Vec3 ToLocal(Vec3 world) => Rotation.Undo(world - Offset) * (1 / Scale);
}
