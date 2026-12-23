using LayerSmith.Core.Geometry;

namespace LayerSmith.Presenters;

/// <summary>繞著目標點旋轉的透視攝影機。只有數學，畫面與點選共用同一組公式。</summary>
public sealed record OrbitCamera(Vec3 Target, double Distance, double YawDegrees = -60, double PitchDegrees = 30)
{
    private const double FieldOfViewDegrees = 40;
    private const double MinDistance = 1;
    private const double MaxDistance = 20_000;

    private static readonly double TanHalf = Math.Tan(FieldOfViewDegrees * Math.PI / 360);

    public Vec3 Forward
    {
        get
        {
            double yaw = YawDegrees * Math.PI / 180, pitch = PitchDegrees * Math.PI / 180;
            return new Vec3(-Math.Cos(pitch) * Math.Cos(yaw), -Math.Cos(pitch) * Math.Sin(yaw), -Math.Sin(pitch));
        }
    }

    public Vec3 Position => Target - Forward * Distance;
    private Vec3 Right => Vec3.Cross(Forward, new Vec3(0, 0, 1)).Normalized();
    private Vec3 Up => Vec3.Cross(Right, Forward);

    public static OrbitCamera Framing(Bounds3 bounds) => new OrbitCamera(default, 1).Focus(bounds);

    /// <summary>保持視角，移到剛好看得見整個範圍的位置。</summary>
    public OrbitCamera Focus(Bounds3 bounds) => this with
    {
        Target = bounds.Center,
        Distance = Math.Clamp(Math.Max(bounds.Size.Length / 2, 2) / Math.Sin(FieldOfViewDegrees * Math.PI / 360), MinDistance, MaxDistance),
    };

    /// <summary>仰角限制在 ±89 度，避免上下方向翻轉。</summary>
    public OrbitCamera Orbit(double yaw, double pitch) => this with
    {
        YawDegrees = (YawDegrees + yaw) % 360, PitchDegrees = Math.Clamp(PitchDegrees + pitch, -89, 89),
    };

    public OrbitCamera Zoom(double factor) => this with { Distance = Math.Clamp(Distance * factor, MinDistance, MaxDistance) };

    /// <summary>依滑鼠移動的像素數平移，使目標平面上的點跟著游標走。</summary>
    public OrbitCamera Pan(double dx, double dy, int viewHeight)
    {
        double mmPerPixel = 2 * Distance * TanHalf / Math.Max(1, viewHeight);
        return this with { Target = Target - Right * (dx * mmPerPixel) + Up * (dy * mmPerPixel) };
    }

    /// <summary>通過某個像素的視線方向；起點為 <see cref="Position"/>。</summary>
    public Vec3 RayThrough(double x, double y, int width, int height)
    {
        double nx = 2 * x / width - 1, ny = 1 - 2 * y / height;
        return (Forward + Right * (nx * TanHalf * width / height) + Up * (ny * TanHalf)).Normalized();
    }

    /// <summary>世界座標轉為裁切座標的 4×4 矩陣，依 OpenGL 慣例以行為主排列。</summary>
    public float[] ViewProjection(int width, int height)
    {
        double near = Math.Max(0.05, Distance / 200), far = Distance * 4 + 2000;
        double sy = 1 / TanHalf, sx = sy * height / Math.Max(1, width);
        double a = -(far + near) / (far - near), b = -2 * far * near / (far - near);
        Vec3 r = Right * sx, u = Up * sy, f = Forward, p = Position;
        // 視線深度 d = f·(v − p)，裁切座標 z = −a·d + b，w = d。
        return
        [
            (float)r.X, (float)u.X, (float)(-a * f.X), (float)f.X,
            (float)r.Y, (float)u.Y, (float)(-a * f.Y), (float)f.Y,
            (float)r.Z, (float)u.Z, (float)(-a * f.Z), (float)f.Z,
            (float)-Vec3.Dot(r, p), (float)-Vec3.Dot(u, p), (float)(a * Vec3.Dot(f, p) + b), (float)-Vec3.Dot(f, p),
        ];
    }
}
