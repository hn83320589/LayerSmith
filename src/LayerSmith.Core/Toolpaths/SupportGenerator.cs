using LayerSmith.Core.Geometry;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;

namespace LayerSmith.Core.Toolpaths;

/// <summary>依懸空角度產生支撐區域。</summary>
public static class SupportGenerator
{
    public const double MinOverhangAreaMm2 = 1;

    /// <summary>相鄰層的支撐範圍重疊量，避免座標捨入在接縫處留下裂縫。</summary>
    private const double SeamOverlapMm = 0.01;

    /// <summary>
    /// 懸空區域 = 本層輪廓 − 偏移(下一層輪廓, 層高 × tan θ)，忽略面積過小的部分。
    /// </summary>
    public static Region Overhang(Region current, Region below, PrintSettings settings)
    {
        var overhang = current.Subtract(below.Offset(Reach(settings)));
        var result = Region.Empty;
        foreach (var part in overhang.Split())
        {
            if (part.AreaMm2 >= MinOverhangAreaMm2)
            {
                result = result.Union(part);
            }
        }

        return result;
    }

    /// <summary>
    /// 懸空區域往回補到與下層輪廓相接。斜面每層的懸空區域之間隔著寬 h·tan θ 的空隙，
    /// 不補的話支撐會碎成許多細條，印出來沒有作用。
    /// </summary>
    private static Region Footprint(Region overhang, Region current, Region below, PrintSettings settings) =>
        overhang.IsEmpty
            ? overhang
            : overhang.Offset(Reach(settings) + SeamOverlapMm).Intersect(current).Subtract(below.Offset(-SeamOverlapMm));

    private static double Reach(PrintSettings settings) => settings.LayerHeight * Math.Tan(settings.SupportAngle * Math.PI / 180);

    /// <summary>
    /// 每層的支撐區域。支撐從懸空處下方隔一層開始往下延伸，碰到模型表面為止，每層另外扣除
    /// 外擴後的模型輪廓。只因水平間距而扣掉的部分會在更下層恢復，否則斜面下方永遠不會有支撐。
    /// </summary>
    public static Region[] Generate(IReadOnlyList<SliceResult> slices, PrintSettings settings, ParallelOptions options)
    {
        var overhangs = new Region[slices.Count];
        var keepOut = new Region[slices.Count];
        Parallel.For(0, slices.Count, options, i =>
        {
            if (i == 0)
            {
                overhangs[i] = Region.Empty;
            }
            else
            {
                Region current = slices[i].Region, below = slices[i - 1].Region;
                overhangs[i] = Footprint(Overhang(current, below, settings), current, below, settings);
            }

            keepOut[i] = slices[i].Region.Offset(settings.SupportGap);
        });

        var support = new Region[slices.Count];
        var carried = Region.Empty;
        for (int i = slices.Count - 1; i >= 0; i--)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            if (i + 2 < slices.Count)
            {
                carried = carried.Union(overhangs[i + 2]);
            }

            carried = carried.Subtract(slices[i].Region);
            support[i] = carried.Subtract(keepOut[i]);
        }

        return support;
    }
}
