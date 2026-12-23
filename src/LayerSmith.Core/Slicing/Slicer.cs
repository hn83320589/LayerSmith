using Clipper2Lib;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Repair;

namespace LayerSmith.Core.Slicing;

/// <summary>無法封閉的輪廓開口。</summary>
public readonly record struct ContourGap(double X, double Y, double WidthMm);

/// <summary>單一高度的切片結果。</summary>
public sealed record SliceResult(Region Region, IReadOnlyList<ContourGap> JoinedGaps, IReadOnlyList<ContourGap> OpenGaps);

/// <summary>
/// 把網格切成封閉輪廓。頂點高度 ≥ 平面視為上方，其餘為下方；平面恰好通過頂點、
/// 邊或水平面時，結果等同於從下方逼近的極限，輪廓必定封閉。
/// </summary>
public static class Slicer
{
    public const double MaxJoinableGapMm = 0.1;

    /// <summary>小於此值的接合只是座標捨入或共用邊，不需告知使用者。</summary>
    private const double ReportableGapMm = 0.001;

    /// <summary>切出所有層。layerDone 可能由多個執行緒同時呼叫。</summary>
    public static SliceResult[] Slice(
        IReadOnlyList<RepairedModel> models, LayerInfo[] layers, ParallelOptions? options = null, Action? layerDone = null)
    {
        var buckets = models.Select(m => LayerBuckets.Create(m.Mesh, layers)).ToArray();
        var results = new SliceResult[layers.Length];
        Parallel.For(0, layers.Length, options ?? new ParallelOptions(), i =>
        {
            var parts = new SliceResult[models.Count];
            for (int m = 0; m < parts.Length; m++)
            {
                parts[m] = SliceModel(models[m], buckets[m].TrianglesOf(i), layers[i].Middle);
            }

            results[i] = Merge(parts);
            layerDone?.Invoke();
        });
        return results;
    }

    /// <summary>在任意高度切一片。</summary>
    public static SliceResult SliceAt(RepairedModel model, double z) =>
        SliceModel(model, Enumerable.Range(0, model.Mesh.Triangles.Length).ToArray(), z);

    private static SliceResult Merge(SliceResult[] parts)
    {
        if (parts.Length == 1)
        {
            return parts[0];
        }

        var region = Region.Empty;
        foreach (var part in parts)
        {
            region = region.Union(part.Region);
        }

        return new SliceResult(region, [.. parts.SelectMany(p => p.JoinedGaps)], [.. parts.SelectMany(p => p.OpenGaps)]);
    }

    private static SliceResult SliceModel(RepairedModel model, ReadOnlySpan<int> triangles, double z)
    {
        var segments = CollectSegments(model, triangles, z);
        if (segments.Count == 0)
        {
            return new SliceResult(Region.Empty, [], []);
        }

        var contours = new Paths64();
        var openChains = ContourChainer.Chain(segments, contours);
        var joined = new List<ContourGap>();
        var open = new List<ContourGap>();
        if (openChains.Count > 0)
        {
            ContourChainer.JoinOpenChains(openChains, contours, joined, open);
            joined.RemoveAll(g => g.WidthMm <= ReportableGapMm);
        }

        return new SliceResult(Region.FromContours(contours), joined, open);
    }

    private static List<Segment> CollectSegments(RepairedModel model, ReadOnlySpan<int> triangles, double z)
    {
        var vertices = model.Mesh.Vertices;
        var segments = new List<Segment>(triangles.Length);
        foreach (int index in triangles)
        {
            var t = model.Mesh.Triangles[index];
            bool a = vertices[t.A].Z >= z, b = vertices[t.B].Z >= z, c = vertices[t.C].Z >= z;
            if (a == b && b == c)
            {
                continue;
            }

            // 每個三角形恰有一條邊往下穿過平面、一條往上。面朝外時，由往下的邊走到往上的邊，實體在左側。
            int down = 0, up = 0;
            Classify(a, b, 0);
            Classify(b, c, 1);
            Classify(c, a, 2);
            segments.Add(new Segment(
                model.EdgeIds[index * 3 + down], model.EdgeIds[index * 3 + up],
                Intersect(vertices, t, down, z), Intersect(vertices, t, up, z), model.ShellOf[index]));

            void Classify(bool from, bool to, int edge)
            {
                if (from && !to)
                {
                    down = edge;
                }
                else if (!from && to)
                {
                    up = edge;
                }
            }
        }

        return segments;
    }

    /// <summary>固定由編號小的頂點內插，相鄰三角形因此得到完全相同的交點。</summary>
    private static Point64 Intersect(Vec3[] vertices, Triangle t, int edge, double z)
    {
        var (i, j) = edge switch
        {
            0 => (t.A, t.B),
            1 => (t.B, t.C),
            _ => (t.C, t.A),
        };
        Vec3 p = vertices[Math.Min(i, j)], q = vertices[Math.Max(i, j)];
        double s = (z - p.Z) / (q.Z - p.Z);
        return new Point64(Region.ToUnits(p.X + s * (q.X - p.X)), Region.ToUnits(p.Y + s * (q.Y - p.Y)));
    }
}

/// <summary>三角形與平面的交線，端點以網格邊編號識別。</summary>
internal readonly record struct Segment(int StartEdge, int EndEdge, Point64 Start, Point64 End, int Shell);

/// <summary>把三角形依高度分到會碰到的層，每層不必掃描整個模型。</summary>
internal sealed class LayerBuckets
{
    private readonly int[] _starts;
    private readonly int[] _triangles;

    private LayerBuckets(int[] starts, int[] triangles)
    {
        _starts = starts;
        _triangles = triangles;
    }

    public ReadOnlySpan<int> TrianglesOf(int layer) => _triangles.AsSpan(_starts[layer], _starts[layer + 1] - _starts[layer]);

    public static LayerBuckets Create(Mesh mesh, LayerInfo[] layers)
    {
        double[] planes = Array.ConvertAll(layers, l => l.Middle);
        var first = new int[mesh.Triangles.Length];
        var last = new int[mesh.Triangles.Length];
        var starts = new int[layers.Length + 1];
        for (int t = 0; t < first.Length; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            double za = mesh.Vertices[a].Z, zb = mesh.Vertices[b].Z, zc = mesh.Vertices[c].Z;
            first[t] = CountPlanes(planes, Math.Min(za, Math.Min(zb, zc)));
            last[t] = CountPlanes(planes, Math.Max(za, Math.Max(zb, zc)));
            for (int i = first[t]; i < last[t]; i++)
            {
                starts[i + 1]++;
            }
        }

        for (int i = 0; i < layers.Length; i++)
        {
            starts[i + 1] = checked(starts[i + 1] + starts[i]);
        }

        var next = starts.ToArray();
        var items = new int[starts[^1]];
        for (int t = 0; t < first.Length; t++)
        {
            for (int i = first[t]; i < last[t]; i++)
            {
                items[next[i]++] = t;
            }
        }

        return new LayerBuckets(starts, items);
    }

    /// <summary>高度 ≤ z 的平面數；與「頂點 ≥ 平面為上方」的規則一致。</summary>
    private static int CountPlanes(double[] planes, double z)
    {
        int low = 0, high = planes.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (planes[middle] <= z)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
