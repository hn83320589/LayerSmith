namespace LayerSmith.Core.Planning;

public enum MotionType
{
    Travel,
    Extrude,
    LiftZ,
    Retract,
    Prime,
}

/// <summary>單一動作；一個動作對應一行 G-code。Extrusion 的單位為 0.00001 mm。</summary>
public readonly record struct Motion(MotionType Type, GridPoint Target, int Z, long Extrusion, int Feed);

/// <summary>把列印計畫展開成動作序列。</summary>
public static class MotionSequence
{
    public const double ExtrusionUnitsPerMm = 100_000;

    /// <summary>
    /// 展開單一層。extruded 為跨層的累計擠出量：每段輸出值取「理論累計 − 已輸出累計」，
    /// 捨入誤差因此不會累積。
    /// </summary>
    public static IEnumerable<Motion> Expand(PlannedLayer layer, MotionSettings settings, ExtrusionCounter extruded)
    {
        long retract = (long)Math.Round(settings.RetractMm * ExtrusionUnitsPerMm);
        bool lifted = false;
        foreach (var path in layer.Paths)
        {
            var position = path.Points[0];
            if (path.RetractBefore)
            {
                yield return new Motion(MotionType.Retract, position, layer.Z, -retract, settings.RetractFeed);
            }

            if (!lifted)
            {
                yield return new Motion(MotionType.LiftZ, position, layer.Z, 0, settings.ZFeed);
                lifted = true;
            }

            yield return new Motion(MotionType.Travel, position, layer.Z, 0, settings.TravelFeed);
            if (path.RetractBefore)
            {
                yield return new Motion(MotionType.Prime, position, layer.Z, retract, settings.RetractFeed);
            }

            double length = path.LengthMm;
            double done = 0;
            for (int i = 1; i < path.Points.Length; i++)
            {
                done += path.Points[i - 1].DistanceTo(path.Points[i]);
                long units = extruded.Advance(path.FilamentMm * (done / length));
                yield return new Motion(MotionType.Extrude, path.Points[i], layer.Z, units, path.Feed);
            }

            extruded.EndPath(path.FilamentMm);
        }
    }
}

/// <summary>累計擠出量，負責把捨入餘數帶到下一段。</summary>
public sealed class ExtrusionCounter
{
    private double _completed;
    private long _emitted;

    /// <summary>目前路徑進行到 withinPath（公釐）時，這一段應輸出的量。</summary>
    public long Advance(double withinPath)
    {
        long target = (long)Math.Round((_completed + withinPath) * MotionSequence.ExtrusionUnitsPerMm);
        long units = target - _emitted;
        _emitted = target;
        return units;
    }

    public void EndPath(double pathFilament) => _completed += pathFilament;
}
