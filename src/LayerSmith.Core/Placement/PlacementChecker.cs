using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Placement;

/// <summary>列印範圍，原點在左前角。</summary>
public readonly record struct BuildVolume(double X, double Y, double Z);

public abstract record PlacementIssue(string Message);

public sealed record OutOfVolumeIssue(int Model, string Message) : PlacementIssue(Message);

public sealed record OverlapIssue(int First, int Second, string Message) : PlacementIssue(Message);

/// <summary>檢查模型是否超出列印範圍或互相重疊。</summary>
public static class PlacementChecker
{
    private const double ToleranceMm = 1e-6;

    /// <summary>models 為已套用擺放位置的網格。</summary>
    public static List<PlacementIssue> Check(IReadOnlyList<(string Name, Mesh Mesh)> models, BuildVolume volume)
    {
        var issues = new List<PlacementIssue>();
        var bounds = models.Select(m => m.Mesh.ComputeBounds()).ToArray();
        for (int i = 0; i < models.Count; i++)
        {
            var sides = SidesOutside(bounds[i], volume);
            if (sides.Count > 0)
            {
                issues.Add(new OutOfVolumeIssue(i, $"「{models[i].Name}」超出列印範圍：{string.Join("、", sides)}。"));
            }
        }

        var trees = models.Select(m => new Lazy<TriangleBvh>(() => new TriangleBvh(m.Mesh))).ToArray();
        for (int i = 0; i < models.Count; i++)
        {
            for (int j = i + 1; j < models.Count; j++)
            {
                if (bounds[i].Intersects(bounds[j]) && Overlaps(i, j))
                {
                    issues.Add(new OverlapIssue(i, j, $"「{models[i].Name}」與「{models[j].Name}」互相重疊。"));
                }
            }
        }

        return issues;

        bool Overlaps(int i, int j)
        {
            var shrunk = SolidQueries.Shrink(models[j].Mesh); // 微幅縮小，僅接觸的模型不算重疊。
            return SolidQueries.Overlaps(models[i].Mesh, trees[i].Value, shrunk, new TriangleBvh(shrunk));
        }
    }

    private static List<string> SidesOutside(Bounds3 b, BuildVolume volume)
    {
        var sides = new List<string>();
        Add(-b.Min.X, "左側");
        Add(b.Max.X - volume.X, "右側");
        Add(-b.Min.Y, "前側");
        Add(b.Max.Y - volume.Y, "後側");
        Add(b.Max.Z - volume.Z, "上方");
        return sides;

        void Add(double excess, string side)
        {
            if (excess > ToleranceMm)
            {
                sides.Add($"{side}多出 {Math.Max(excess, 0.01):0.00} mm");
            }
        }
    }
}
