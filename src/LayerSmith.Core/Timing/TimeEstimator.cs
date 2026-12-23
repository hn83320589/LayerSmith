using LayerSmith.Core.Planning;

namespace LayerSmith.Core.Timing;

/// <summary>
/// 梯形速度估時，加速度固定。相鄰兩段的轉角速度上限為 min(v₁, v₂)·max(0, cos φ)；
/// 回抽、回填與 Z 軸移動前後速度為 0。正向與反向各掃一次，使每段的進出速度都可達成。
/// </summary>
public sealed class TimeEstimator(double acceleration)
{
    private readonly List<Block> _run = [];
    private GridPoint _position;
    private int _z;

    private readonly record struct Block(double Length, double Speed, double DirectionX, double DirectionY);

    /// <summary>已結算的秒數；呼叫 <see cref="Flush"/> 後才包含最後一段連續移動。</summary>
    public double Seconds { get; private set; }

    public static double Estimate(PrintPlan plan)
    {
        var estimator = new TimeEstimator(plan.Motion.Acceleration);
        var extruded = new ExtrusionCounter();
        foreach (var motion in plan.Layers.SelectMany(l => MotionSequence.Expand(l, plan.Motion, extruded)))
        {
            estimator.Add(motion);
        }

        return estimator.Flush();
    }

    public void Add(Motion motion)
    {
        double speed = motion.Feed / 60.0;
        switch (motion.Type)
        {
            case MotionType.Travel or MotionType.Extrude:
                double length = _position.DistanceTo(motion.Target);
                if (length > 0)
                {
                    double dx = motion.Target.XMm - _position.XMm, dy = motion.Target.YMm - _position.YMm;
                    _run.Add(new Block(length, speed, dx / length, dy / length));
                }

                _position = motion.Target;
                break;
            case MotionType.LiftZ:
                Flush();
                Seconds += Trapezoid(Math.Abs((double)motion.Z - _z) / GridPoint.UnitsPerMm, 0, 0, speed);
                _z = motion.Z;
                break;
            default:
                Flush();
                Seconds += Trapezoid(Math.Abs(motion.Extrusion) / MotionSequence.ExtrusionUnitsPerMm, 0, 0, speed);
                break;
        }
    }

    /// <summary>結算目前的連續移動（起點與終點速度為 0）。</summary>
    public double Flush()
    {
        int n = _run.Count;
        if (n == 0)
        {
            return Seconds;
        }

        var junction = new double[n + 1];
        for (int i = 1; i < n; i++)
        {
            double cosine = _run[i - 1].DirectionX * _run[i].DirectionX + _run[i - 1].DirectionY * _run[i].DirectionY;
            junction[i] = Math.Min(_run[i - 1].Speed, _run[i].Speed) * Math.Clamp(cosine, 0, 1);
        }

        for (int i = 1; i <= n; i++)
        {
            junction[i] = Math.Min(junction[i], Reachable(junction[i - 1], _run[i - 1].Length));
        }

        for (int i = n - 1; i >= 0; i--)
        {
            junction[i] = Math.Min(junction[i], Reachable(junction[i + 1], _run[i].Length));
        }

        for (int i = 0; i < n; i++)
        {
            Seconds += Trapezoid(_run[i].Length, junction[i], junction[i + 1], _run[i].Speed);
        }

        _run.Clear();
        return Seconds;
    }

    private double Reachable(double speed, double length) => Math.Sqrt(speed * speed + 2 * acceleration * length);

    private double Trapezoid(double length, double entry, double exit, double cruise)
    {
        if (length <= 0)
        {
            return 0;
        }

        double peak = Math.Min(cruise, Math.Sqrt(acceleration * length + (entry * entry + exit * exit) / 2));
        double ramps = (2 * peak * peak - entry * entry - exit * exit) / (2 * acceleration);
        return (2 * peak - entry - exit) / acceleration + Math.Max(0, length - ramps) / peak;
    }
}
