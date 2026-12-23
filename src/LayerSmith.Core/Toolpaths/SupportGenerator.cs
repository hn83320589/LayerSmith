using LayerSmith.Core.Geometry;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;

namespace LayerSmith.Core.Toolpaths;

/// <summary>依懸空角度產生支撐區域。</summary>
public static class SupportGenerator
{
    public const double MinOverhangAreaMm2 = 1;

    /// <summary>
    /// 懸空區域 = 本層輪廓 − 偏移(下一層輪廓, 層高 × tan θ)，忽略面積過小的部分。
    /// </summary>
    public static Region Overhang(Region current, Region below, PrintSettings settings)
    {
        double reach = settings.LayerHeight * Math.Tan(settings.SupportAngle * Math.PI / 180);
        var overhang = current.Subtract(below.Offset(reach));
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
    /// 每層的支撐區域。支撐從懸空處下方隔一層開始往下延伸，碰到模型表面為止，每層另外扣除
    /// 外擴後的模型輪廓。只因水平間距而扣掉的部分會在更下層恢復，否則斜面下方永遠不會有支撐。
    /// </summary>
    public static Region[] Generate(IReadOnlyList<SliceResult> slices, PrintSettings settings, ParallelOptions options)
    {
        var overhangs = new Region[slices.Count];
        var keepOut = new Region[slices.Count];
        Parallel.For(0, slices.Count, options, i =>
        {
            overhangs[i] = i == 0 ? Region.Empty : Overhang(slices[i].Region, slices[i - 1].Region, settings);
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
