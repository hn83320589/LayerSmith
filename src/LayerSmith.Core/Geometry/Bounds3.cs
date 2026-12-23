namespace LayerSmith.Core.Geometry;

/// <summary>軸對齊包圍盒。</summary>
public readonly record struct Bounds3(Vec3 Min, Vec3 Max)
{
    public static readonly Bounds3 Empty = new(
        new Vec3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity),
        new Vec3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity));

    public bool IsEmpty => Min.X > Max.X;
    public Vec3 Size => IsEmpty ? default : Max - Min;
    public Vec3 Center => (Min + Max) * 0.5;

    public Bounds3 Include(Vec3 p) => new(Vec3.Min(Min, p), Vec3.Max(Max, p));
    public Bounds3 Union(Bounds3 other) => new(Vec3.Min(Min, other.Min), Vec3.Max(Max, other.Max));

    public bool Intersects(Bounds3 o) =>
        Min.X <= o.Max.X && Max.X >= o.Min.X &&
        Min.Y <= o.Max.Y && Max.Y >= o.Min.Y &&
        Min.Z <= o.Max.Z && Max.Z >= o.Min.Z;

    public bool Contains(Bounds3 o) =>
        Min.X <= o.Min.X && Max.X >= o.Max.X &&
        Min.Y <= o.Min.Y && Max.Y >= o.Max.Y &&
        Min.Z <= o.Min.Z && Max.Z >= o.Max.Z;
}
