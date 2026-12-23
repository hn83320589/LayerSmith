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

    public Mesh Apply(Mesh mesh)
    {
        var turned = mesh.Map(v => Rotation.Apply(v) * Scale);
        var bounds = turned.ComputeBounds();
        var offset = new Vec3(X - bounds.Center.X, Y - bounds.Center.Y, -bounds.Min.Z);
        for (int i = 0; i < turned.Vertices.Length; i++)
        {
            turned.Vertices[i] += offset;
        }

        return turned;
    }
}
