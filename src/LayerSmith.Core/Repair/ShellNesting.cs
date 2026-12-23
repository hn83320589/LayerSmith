using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>計算每個殼被多少個不相交的殼完全包住。</summary>
internal sealed record ShellNesting(int[] Depth, int OverlappingPairs, bool HasAmbiguousCore)
{
    public static ShellNesting Compute(Mesh[] shells)
    {
        int count = shells.Length;
        var depth = new int[count];
        if (count < 2)
        {
            return new ShellNesting(depth, 0, false);
        }

        var bounds = Array.ConvertAll(shells, s => s.ComputeBounds());
        var trees = Array.ConvertAll(shells, s => new Lazy<TriangleBvh>(() => new TriangleBvh(s)));
        var shrunk = Array.ConvertAll(shells, s => new Lazy<Mesh>(() => SolidQueries.Shrink(s)));
        var shrunkTrees = Array.ConvertAll(shrunk, s => new Lazy<TriangleBvh>(() => new TriangleBvh(s.Value)));
        var byX = Enumerable.Range(0, count).OrderBy(i => bounds[i].Min.X).ToArray();
        var containers = Enumerable.Range(0, count).Select(_ => new HashSet<int>()).ToArray();
        var overlaps = new List<(int, int)>();

        for (int a = 0; a < count; a++)
        {
            for (int b = a + 1; b < count && bounds[byX[b]].Min.X <= bounds[byX[a]].Max.X; b++)
            {
                int i = byX[a], j = byX[b];
                if (!bounds[i].Intersects(bounds[j]))
                {
                    continue;
                }

                if (Contains(i, j))
                {
                    containers[j].Add(i);
                }
                else if (Contains(j, i))
                {
                    containers[i].Add(j);
                }
                else if (SolidQueries.Overlaps(shells[i], trees[i].Value, shrunk[j].Value, shrunkTrees[j].Value))
                {
                    overlaps.Add((i, j));
                }
            }
        }

        for (int s = 0; s < count; s++)
        {
            depth[s] = containers[s].Count;
        }

        // 兩個互相重疊的空腔，交集內又有實體：切層時的環繞數為 1 − 2 + 1 = 0，該實體會消失。
        bool ambiguous = overlaps.Any(pair => depth[pair.Item1] % 2 == 1 && depth[pair.Item2] % 2 == 1
            && containers.Any(c => c.Contains(pair.Item1) && c.Contains(pair.Item2)));
        return new ShellNesting(depth, overlaps.Count, ambiguous);

        bool Contains(int outer, int inner) =>
            bounds[outer].Contains(bounds[inner])
            && SolidQueries.ContainsWithoutCrossing(shells[outer], trees[outer].Value, shrunk[inner].Value, shrunkTrees[inner].Value);
    }
}
