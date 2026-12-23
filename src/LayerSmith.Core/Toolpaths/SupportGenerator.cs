using LayerSmith.Core.Geometry;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;

namespace LayerSmith.Core.Toolpaths;

/// <summary>依懸空角度產生支撐區域。</summary>
public static class SupportGenerator
{
    /// <summary>相連的懸空範圍，各層面積合計不到此值時不加支撐。</summary>
    public const double MinOverhangAreaMm2 = 1;

    /// <summary>忽略的懸空範圍達到此值才告知使用者；更小的範圍不到半個線寬見方。</summary>
    private const double ReportableAreaMm2 = 0.05;

    /// <summary>相鄰層的支撐範圍重疊量，避免座標捨入在接縫處留下裂縫。</summary>
    private const double SeamOverlapMm = 0.01;

    /// <summary>比這更窄的懸空是座標捨入造成的，斜面角度恰為設定值時每層都會出現。</summary>
    private const double RoundingWidthMm = 0.001;

    /// <summary>某一層中一塊相連的支撐來源。Area 只計公式算出的懸空面積，不含往回補的部分。</summary>
    private sealed record Patch(int Layer, Region Footprint, double Area);

    /// <summary>懸空區域 = 本層輪廓 − 偏移(下一層輪廓, 層高 × tan θ)。</summary>
    public static Region Overhang(Region current, Region below, PrintSettings settings) =>
        current.Subtract(below.Offset(Reach(settings)));

    /// <summary>
    /// 懸空區域往回補到與下層輪廓相接。斜面每層的懸空區域之間隔著寬 h·tan θ 的空隙，
    /// 不補的話支撐會碎成許多細條，印出來沒有作用。
    /// </summary>
    private static Region Footprint(Region overhang, Region current, Region below, PrintSettings settings) =>
        overhang.Offset(Reach(settings) + SeamOverlapMm).Intersect(current).Subtract(below.Offset(-SeamOverlapMm));

    private static double Reach(PrintSettings settings) => settings.LayerHeight * Math.Tan(settings.SupportAngle * Math.PI / 180);

    /// <summary>
    /// 每層的支撐區域，以及因面積太小而沒有加支撐的懸空範圍。支撐從懸空處下方隔一層開始往下延伸，
    /// 碰到模型表面為止，每層另外扣除外擴後的模型輪廓。只因水平間距而扣掉的部分會在更下層恢復，
    /// 否則斜面下方永遠不會有支撐。
    /// </summary>
    public static (Region[] Support, UnsupportedArea?[] Ignored) Generate(
        IReadOnlyList<SliceResult> slices, PrintSettings settings, ParallelOptions options)
    {
        var patches = new Patch[slices.Count][];
        var keepOut = new Region[slices.Count];
        Parallel.For(0, slices.Count, options, i =>
        {
            // 第 1 層的正下方隔一層就是底板，沒有空間放支撐。
            patches[i] = i < 2 ? [] : FindPatches(slices[i].Region, slices[i - 1].Region, i, settings);
            keepOut[i] = slices[i].Region.Offset(settings.SupportGap);
        });

        var (overhangs, ignored) = SelectByTotalArea(patches, options);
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

        return (support, ignored);
    }

    private static Patch[] FindPatches(Region current, Region below, int layer, PrintSettings settings)
    {
        var overhang = Region.Empty;
        foreach (var part in Overhang(current, below, settings).Split())
        {
            if (!part.Offset(-RoundingWidthMm / 2).IsEmpty)
            {
                overhang = overhang.Union(part);
            }
        }

        return overhang.IsEmpty
            ? []
            : [.. Footprint(overhang, current, below, settings).Split().Select(f => new Patch(layer, f, f.Intersect(overhang).AreaMm2))];
    }

    /// <summary>
    /// 把上下層相連的懸空範圍併成一組，以整組的面積合計判斷是否太小。只看單層的話，
    /// 層高越小每層越窄，同一個斜面會因為層高不同而有或沒有支撐。
    /// </summary>
    private static (Region[] Kept, UnsupportedArea?[] Ignored) SelectByTotalArea(Patch[][] patches, ParallelOptions options)
    {
        var links = new List<(int Lower, int Upper)>[patches.Length];
        Parallel.For(0, patches.Length, options, i =>
        {
            links[i] = [];
            for (int a = 0; i + 1 < patches.Length && a < patches[i].Length; a++)
            {
                for (int b = 0; b < patches[i + 1].Length; b++)
                {
                    if (!patches[i][a].Footprint.Intersect(patches[i + 1][b].Footprint).IsEmpty)
                    {
                        links[i].Add((a, b));
                    }
                }
            }
        });

        // 每組以最下層的一塊為代表，合計累加在代表上。
        var parent = new Dictionary<(int Layer, int Index), (int, int)>();
        var total = new Dictionary<(int Layer, int Index), double>();
        for (int i = 0; i < patches.Length; i++)
        {
            for (int a = 0; a < patches[i].Length; a++)
            {
                parent[(i, a)] = (i, a);
                total[(i, a)] = patches[i][a].Area;
            }
        }

        for (int i = 0; i < links.Length; i++)
        {
            foreach (var (lower, upper) in links[i])
            {
                var x = Root((i, lower));
                var y = Root((i + 1, upper));
                if (x != y)
                {
                    parent[y] = x;
                    total[x] += total[y];
                }
            }
        }

        var kept = new Region[patches.Length];
        var ignored = new UnsupportedArea?[patches.Length];
        for (int i = 0; i < patches.Length; i++)
        {
            kept[i] = Region.Empty;
            var small = Region.Empty;
            double smallArea = 0;
            for (int a = 0; a < patches[i].Length; a++)
            {
                double area = total[Root((i, a))];
                if (area >= MinOverhangAreaMm2)
                {
                    kept[i] = kept[i].Union(patches[i][a].Footprint);
                }
                else if (area >= ReportableAreaMm2)
                {
                    small = small.Union(patches[i][a].Footprint);
                    smallArea += patches[i][a].Area;
                }
            }

            ignored[i] = small.IsEmpty ? null : new UnsupportedArea(i, smallArea, small);
        }

        return (kept, ignored);

        (int, int) Root((int, int) node)
        {
            while (parent[node] != node)
            {
                node = parent[node] = parent[parent[node]];
            }

            return node;
        }
    }
}
