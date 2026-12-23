using LayerSmith.Core.Geometry;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;

namespace LayerSmith.Core.Toolpaths;

/// <summary>由各層輪廓產生外牆、實心層、內部填充與支撐路徑。</summary>
public static class ToolpathGenerator
{
    public const double ThinAreaThresholdMm2 = 0.05;
    public const int SupportGroup = -1;

    /// <summary>填充區域與最內圈外牆的重疊量（線寬倍數），確保兩者黏合。</summary>
    private const double FillOverlap = 0.15;

    private const double SupportLineAngle = 0;

    public static LayerToolpaths[] Generate(
        IReadOnlyList<SliceResult> slices, PrintSettings settings, ParallelOptions? options = null, Action? layerDone = null)
    {
        options ??= new ParallelOptions();
        var (support, ignored) = settings.SupportEnabled
            ? SupportGenerator.Generate(slices, settings, options)
            : (Enumerable.Repeat(Region.Empty, slices.Count).ToArray(), new UnsupportedArea?[slices.Count]);
        var result = new LayerToolpaths[slices.Count];
        Parallel.For(0, slices.Count, options, i =>
        {
            result[i] = GenerateLayer(slices, i, support[i], settings) with { Ignored = ignored[i] };
            layerDone?.Invoke();
        });
        IgnoreMissesAboveSupport(result);
        return result;
    }

    /// <summary>
    /// 支撐頂端常比線寬窄而放不下線，但下方幾層就有支撐，只差一兩層高，不需要警告。
    /// 由下往上檢查，只保留一路到底都沒有支撐線的區域。
    /// </summary>
    private static void IgnoreMissesAboveSupport(LayerToolpaths[] layers)
    {
        var carried = Region.Empty; // 前一層中，本身有線或下方有線可依靠的支撐區域。
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i].Unsupported is not { } missed)
            {
                carried = layers[i].Support;
                continue;
            }

            var remaining = Region.Empty;
            foreach (var part in missed.Region.Split())
            {
                if (part.Intersect(carried).IsEmpty)
                {
                    remaining = remaining.Union(part);
                }
            }

            carried = layers[i].Support.Subtract(remaining);
            layers[i] = layers[i] with { Unsupported = remaining.IsEmpty ? null : new UnsupportedArea(i, remaining.AreaMm2, remaining) };
        }
    }

    private static LayerToolpaths GenerateLayer(IReadOnlyList<SliceResult> slices, int layer, Region support, PrintSettings settings)
    {
        double width = settings.LineWidth;
        var contours = slices[layer].Region;
        double angle = layer % 2 == 0 ? 45 : 135;
        var covered = CoveredArea(slices, layer, settings);
        var paths = new List<Toolpath>();
        Region allSolid = Region.Empty, allSparse = Region.Empty;

        int group = 0;
        foreach (var island in contours.Split())
        {
            for (int k = settings.WallCount - 1; k >= 0; k--)
            {
                foreach (var ring in island.Offset(-(k + 0.5) * width).Rings)
                {
                    paths.Add(new Toolpath(k == 0 ? PathKind.OuterWall : PathKind.InnerWall, true, [.. ring], group));
                }
            }

            var fill = island.Offset(-(settings.WallCount - FillOverlap) * width);
            var solid = covered is null ? Region.Empty : fill.Subtract(covered);
            var sparse = covered is null ? fill : fill.Intersect(covered);
            AddLines(solid, PathKind.Solid, width, angle, group);
            if (settings.InfillDensity > 0)
            {
                AddLines(sparse, PathKind.Infill, width / settings.InfillDensity, angle, group);
            }

            allSolid = allSolid.Union(solid);
            allSparse = allSparse.Union(sparse);
            group++;
        }

        var unsupported = AddSupport(support);
        return new LayerToolpaths(
            layer, paths, contours, allSolid, allSparse, support, FindThinAreas(contours, layer, width), unsupported);

        void AddLines(Region region, PathKind kind, double spacing, double direction, int owner)
        {
            foreach (var (from, to) in LineFiller.Fill(region, spacing, direction))
            {
                paths.Add(new Toolpath(kind, false, [from, to], owner));
            }
        }

        UnsupportedArea? AddSupport(Region region)
        {
            var missed = Region.Empty;
            foreach (var part in region.Split())
            {
                int before = paths.Count;

                // 內縮半個線寬，讓線的邊緣（不只中心）也保持設定的水平間距。
                AddLines(part.Offset(-width / 2), PathKind.Support, settings.SupportSpacing, SupportLineAngle, SupportGroup);
                if (paths.Count == before && part.AreaMm2 >= SupportGenerator.MinOverhangAreaMm2)
                {
                    missed = missed.Union(part);
                }
            }

            return missed.IsEmpty ? null : new UnsupportedArea(layer, missed.AreaMm2, missed);
        }
    }

    /// <summary>
    /// 上方 T 層與下方 B 層輪廓的交集；超出模型的層視為空集合。
    /// T 與 B 皆為 0 時沒有任何限制，傳回 null。
    /// </summary>
    private static Region? CoveredArea(IReadOnlyList<SliceResult> slices, int layer, PrintSettings settings)
    {
        if (layer - settings.BottomLayers < 0 || layer + settings.TopLayers >= slices.Count)
        {
            return Region.Empty;
        }

        Region? covered = null;
        for (int j = layer - settings.BottomLayers; j <= layer + settings.TopLayers; j++)
        {
            if (j != layer)
            {
                covered = covered is null ? slices[j].Region : covered.Intersect(slices[j].Region);
            }
        }

        return covered;
    }

    /// <summary>輪廓往內再往外偏移半個線寬後消失的部分，噴嘴無法印出。</summary>
    public static ThinArea? FindThinAreas(Region contours, int layer, double lineWidth)
    {
        // 多擴 0.5 µm，消除座標捨入在完好邊緣留下的極細長條。
        var printable = contours.Offset(-lineWidth / 2).Offset(lineWidth / 2 + 0.0005);
        var thin = contours.Subtract(printable);
        double area = thin.AreaMm2;
        if (area <= ThinAreaThresholdMm2)
        {
            return null;
        }

        double cornerLimit = 3 * lineWidth * Region.UnitsPerMm;
        bool onlyCorners = thin.Split().All(part =>
            part.AreaMm2 < 1e-4 || Math.Max(part.Bounds.MaxX - part.Bounds.MinX, part.Bounds.MaxY - part.Bounds.MinY) <= cornerLimit);
        return new ThinArea(layer, area, onlyCorners, thin);
    }
}
