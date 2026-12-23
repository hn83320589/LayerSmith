using Clipper2Lib;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Slicing;

/// <summary>依網格邊編號把線段串成封閉輪廓，不依賴座標比對。</summary>
internal static class ContourChainer
{
    /// <summary>尚未封閉的線段串。</summary>
    public sealed record OpenChain(Path64 Points, int Shell);

    public static List<OpenChain> Chain(List<Segment> segments, Paths64 contours)
    {
        var byStart = new Dictionary<int, int>(segments.Count);
        var hasPredecessor = new HashSet<int>(segments.Count);
        for (int i = 0; i < segments.Count; i++)
        {
            byStart[segments[i].StartEdge] = i;
            hasPredecessor.Add(segments[i].EndEdge);
        }

        var used = new bool[segments.Count];
        var open = new List<OpenChain>();

        // 先處理沒有前一段的線段（開口的起點），剩下的必定是封閉迴圈。
        for (int i = 0; i < segments.Count; i++)
        {
            if (!hasPredecessor.Contains(segments[i].StartEdge))
            {
                var points = Follow(i);
                points.Add(points.LastEnd);
                open.Add(new OpenChain(points.Path, segments[i].Shell));
            }
        }

        for (int i = 0; i < segments.Count; i++)
        {
            if (!used[i])
            {
                contours.Add(Follow(i).Path);
            }
        }

        return open;

        ChainPoints Follow(int index)
        {
            var points = new ChainPoints();
            while (!used[index])
            {
                used[index] = true;
                points.Add(segments[index].Start);
                points.LastEnd = segments[index].End;
                if (!byStart.TryGetValue(segments[index].EndEdge, out index))
                {
                    break;
                }
            }

            return points;
        }
    }

    private sealed class ChainPoints
    {
        public Path64 Path { get; } = [];
        public Point64 LastEnd { get; set; }

        public void Add(Point64 point) => Path.Add(point);
    }

    /// <summary>把開口的終點接到最近的起點；間隙過大者列入 unresolved。</summary>
    public static void JoinOpenChains(List<OpenChain> chains, Paths64 contours, List<ContourGap> joined, List<ContourGap> unresolved)
    {
        double limit = Slicer.MaxJoinableGapMm * Region.UnitsPerMm;
        var candidates = new List<(double Distance, bool OtherShell, int From, int To)>();
        for (int i = 0; i < chains.Count; i++)
        {
            for (int j = 0; j < chains.Count; j++)
            {
                double distance = Distance(chains[i].Points[^1], chains[j].Points[0]);
                if (distance <= limit)
                {
                    candidates.Add((distance, chains[i].Shell != chains[j].Shell, i, j));
                }
            }
        }

        candidates.Sort();
        var next = new int[chains.Count];
        var previous = new int[chains.Count];
        Array.Fill(next, -1);
        Array.Fill(previous, -1);
        foreach (var (distance, _, from, to) in candidates)
        {
            if (next[from] >= 0 || previous[to] >= 0)
            {
                continue;
            }

            next[from] = to;
            previous[to] = from;
            joined.Add(Gap(chains[from].Points[^1], distance));
        }

        var visited = new bool[chains.Count];
        for (int i = 0; i < chains.Count; i++)
        {
            if (previous[i] >= 0)
            {
                continue;
            }

            int last = i;
            for (int k = i; k >= 0; k = next[k])
            {
                visited[k] = true;
                last = k;
            }

            unresolved.Add(Gap(chains[last].Points[^1], Distance(chains[last].Points[^1], chains[i].Points[0])));
        }

        for (int i = 0; i < chains.Count; i++)
        {
            if (visited[i])
            {
                continue;
            }

            var contour = new Path64();
            for (int k = i; !visited[k]; k = next[k])
            {
                visited[k] = true;
                contour.AddRange(chains[k].Points);
            }

            contours.Add(contour);
        }
    }

    private static ContourGap Gap(Point64 at, double units) => new(Region.ToMm(at.X), Region.ToMm(at.Y), units / Region.UnitsPerMm);

    private static double Distance(Point64 a, Point64 b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
