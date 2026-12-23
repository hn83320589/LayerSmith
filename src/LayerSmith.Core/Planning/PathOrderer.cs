using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Core.Planning;

/// <summary>已量化、尚未決定順序的路徑。封閉路徑的 Points 從接縫開始，且不重複第一點。</summary>
internal sealed record GridPath(PathKind Kind, bool IsClosed, GridPoint[] Points, int Group)
{
    public GridPoint Start => Points[0];
    public GridPoint End => IsClosed ? Points[0] : Points[^1];
}

/// <summary>決定單層的列印順序。</summary>
internal static class PathOrderer
{
    /// <summary>
    /// 最近鄰排序。每座島嶼依序印內牆、外牆、填充，印完才換下一座；
    /// 開放路徑可以反向。距離相同時取產生順序較前者，結果固定。
    /// </summary>
    public static List<GridPath> Order(IReadOnlyList<GridPath> paths, GridPoint position)
    {
        var groups = paths.GroupBy(p => p.Group)
            .Select(g => new Queue<List<GridPath>>(g.GroupBy(Phase).OrderBy(phase => phase.Key).Select(phase => phase.ToList())))
            .ToList();
        var result = new List<GridPath>(paths.Count);
        while (groups.Count > 0)
        {
            int best = 0;
            double bestDistance = double.PositiveInfinity;
            for (int g = 0; g < groups.Count; g++)
            {
                double distance = FindNearest(groups[g].Peek(), position).Distance;
                if (distance < bestDistance)
                {
                    (best, bestDistance) = (g, distance);
                }
            }

            foreach (var phase in groups[best])
            {
                while (phase.Count > 0)
                {
                    var (index, reversed, _) = FindNearest(phase, position);
                    var path = phase[index];
                    phase.RemoveAt(index);
                    if (reversed)
                    {
                        path = path with { Points = [.. path.Points.Reverse()] };
                    }

                    result.Add(path);
                    position = path.End;
                }
            }

            groups.RemoveAt(best);
        }

        return result;
    }

    private static int Phase(GridPath path) => path.Kind switch
    {
        PathKind.InnerWall => 0,
        PathKind.OuterWall => 1,
        _ => 2,
    };

    private static (int Index, bool Reversed, double Distance) FindNearest(List<GridPath> paths, GridPoint from)
    {
        int index = 0;
        bool reversed = false;
        double best = double.PositiveInfinity;
        for (int i = 0; i < paths.Count; i++)
        {
            double start = SquaredDistance(from, paths[i].Start);
            if (start < best)
            {
                (index, reversed, best) = (i, false, start);
            }

            if (!paths[i].IsClosed)
            {
                double end = SquaredDistance(from, paths[i].End);
                if (end < best)
                {
                    (index, reversed, best) = (i, true, end);
                }
            }
        }

        return (index, reversed, best);
    }

    private static double SquaredDistance(GridPoint a, GridPoint b)
    {
        double dx = (double)a.X - b.X, dy = (double)a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}
