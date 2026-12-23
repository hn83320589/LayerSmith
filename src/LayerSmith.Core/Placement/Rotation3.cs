using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Placement;

/// <summary>三維旋轉，以旋轉後的三個座標軸表示。</summary>
public readonly record struct Rotation3(Vec3 AxisX, Vec3 AxisY, Vec3 AxisZ)
{
    public static readonly Rotation3 Identity = new(new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1));

    public Vec3 Apply(Vec3 v) => AxisX * v.X + AxisY * v.Y + AxisZ * v.Z;

    /// <summary>反向旋轉。三軸互相垂直，因此反矩陣就是轉置。</summary>
    public Vec3 Undo(Vec3 v) => new(Vec3.Dot(AxisX, v), Vec3.Dot(AxisY, v), Vec3.Dot(AxisZ, v));

    /// <summary>先套用目前的旋轉，再套用 next。</summary>
    public Rotation3 Then(Rotation3 next)
    {
        // 每次重新正交化，避免多次旋轉後累積誤差造成模型變形。
        var x = next.Apply(AxisX).Normalized();
        var z = Vec3.Cross(x, next.Apply(AxisY)).Normalized();
        return new Rotation3(x, Vec3.Cross(z, x), z);
    }

    public static Rotation3 About(Vec3 axis, double degrees)
    {
        var k = axis.Normalized();
        double c = Exact(Math.Cos(degrees * Math.PI / 180)), s = Exact(Math.Sin(degrees * Math.PI / 180));
        return new Rotation3(Turn(Identity.AxisX), Turn(Identity.AxisY), Turn(Identity.AxisZ));

        Vec3 Turn(Vec3 v) => v * c + Vec3.Cross(k, v) * s + k * (Vec3.Dot(k, v) * (1 - c));

        // 讓 90 度的倍數精確，方塊轉向後仍然平整。
        static double Exact(double value) => Math.Abs(value - Math.Round(value)) < 1e-15 ? Math.Round(value) : value;
    }

    /// <summary>把單位向量 normal 轉到朝下所需的旋轉。</summary>
    public static Rotation3 FaceDown(Vec3 normal)
    {
        var n = normal.Normalized();
        var down = new Vec3(0, 0, -1);
        var axis = Vec3.Cross(n, down);
        if (axis.Length < 1e-12)
        {
            return n.Z < 0 ? Identity : About(new Vec3(1, 0, 0), 180);
        }

        double angle = Math.Atan2(axis.Length, Vec3.Dot(n, down));
        return About(axis, angle * 180 / Math.PI);
    }
}
