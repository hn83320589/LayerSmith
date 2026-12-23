using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>走訪破洞邊界，並以總面積最小的三角化補面。</summary>
internal static class HoleFiller
{
    /// <summary>一個破洞的邊界。HalfEdges 依序相接，Loop 為各半邊的起點。</summary>
    public sealed record Hole(int[] HalfEdges, int[] Loop, bool IsClosed);

    public static List<Hole> FindHoles(Triangle[] triangles, EdgeTable edges)
    {
        var holes = new List<Hole>();
        var visited = new HashSet<int>();
        foreach (int start in edges.BoundaryHalfEdges)
        {
            if (visited.Contains(start))
            {
                continue;
            }

            var halfEdges = new List<int>();
            int current = start;
            while (current >= 0 && visited.Add(current))
            {
                halfEdges.Add(current);
                current = NextBoundary(triangles, edges, current);
            }

            holes.Add(new Hole([.. halfEdges], [.. halfEdges.Select(h => EdgeTable.Ends(triangles, h).From)], current == start));
        }

        return holes;
    }

    /// <summary>繞著終點頂點旋轉，找到下一條邊界；遇到非流形邊或方向不一致時傳回 −1。</summary>
    private static int NextBoundary(Triangle[] triangles, EdgeTable edges, int halfEdge)
    {
        int pivot = EdgeTable.Ends(triangles, halfEdge).To;
        int candidate = EdgeTable.Next(halfEdge);
        while (true)
        {
            int mate = edges.Mate[candidate];
            if (mate == EdgeTable.Boundary)
            {
                return candidate;
            }

            if (mate == EdgeTable.NonManifold || EdgeTable.Ends(triangles, mate).To != pivot)
            {
                return -1;
            }

            candidate = EdgeTable.Next(mate);
            if (candidate == EdgeTable.Next(halfEdge))
            {
                return -1;
            }
        }
    }

    /// <summary>補面；找不到合法的三角化時傳回 null。</summary>
    public static List<Triangle>? Fill(Vec3[] vertices, EdgeTable edges, int[] loop)
    {
        int n = loop.Length;
        if (loop.Distinct().Count() != n)
        {
            return null; // 邊界在同一頂點相交，補面會產生非流形結構。
        }

        var ring = loop.Reverse().ToArray(); // 新的面必須與相鄰的面反向使用同一條邊。
        var cost = new double[n, n];
        var split = new int[n, n];
        for (int span = 2; span < n; span++)
        {
            for (int i = 0; i + span < n; i++)
            {
                int k = i + span;
                cost[i, k] = double.PositiveInfinity;
                if (span < n - 1 && edges.ContainsEdge(ring[i], ring[k]))
                {
                    continue; // 對角線已是模型的邊，再使用會變成非流形邊。
                }

                Vec3 a = vertices[ring[i]], c = vertices[ring[k]];
                for (int j = i + 1; j < k; j++)
                {
                    double total = cost[i, j] + cost[j, k] + Vec3.Cross(vertices[ring[j]] - a, c - a).Length;
                    if (total < cost[i, k])
                    {
                        cost[i, k] = total;
                        split[i, k] = j;
                    }
                }
            }
        }

        if (double.IsPositiveInfinity(cost[0, n - 1]))
        {
            return null;
        }

        var result = new List<Triangle>(n - 2);
        var stack = new Stack<(int, int)>([(0, n - 1)]);
        while (stack.TryPop(out var range))
        {
            var (i, k) = range;
            if (k - i < 2)
            {
                continue;
            }

            int j = split[i, k];
            result.Add(new Triangle(ring[i], ring[j], ring[k]));
            stack.Push((i, j));
            stack.Push((j, k));
        }

        return result;
    }
}
