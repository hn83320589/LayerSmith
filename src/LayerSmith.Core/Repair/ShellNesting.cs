using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>計算每個殼被多少個不相交的殼完全包住。</summary>
internal sealed record ShellNesting(int[] Depth, int OverlappingPairs)
{
    public static ShellNesting Compute(Mesh[] shells)
    {
        int count = shells.Length;
        var depth = new int[count];
        if (count < 2)
        {
            return new ShellNesting(depth, 0);
        }

        var bounds = Array.ConvertAll(shells, s => s.ComputeBounds());
        var trees = Array.ConvertAll(shells, s => new Lazy<TriangleBvh>(() => new TriangleBvh(s)));
        var shrunk = Array.ConvertAll(shells, s => new Lazy<Mesh>(() => SolidQueries.Shrink(s)));
        var shrunkTrees = Array.ConvertAll(shrunk, s => new Lazy<TriangleBvh>(() => new TriangleBvh(s.Value)));
        var byX = Enumerable.Range(0, count).OrderBy(i => bounds[i].Min.X).ToArray();
        int overlapping = 0;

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
                    depth[j]++;
                }
                else if (Contains(j, i))
                {
                    depth[i]++;
                }
                else if (SolidQueries.Overlaps(shells[i], trees[i].Value, shrunk[j].Value, shrunkTrees[j].Value))
                {
                    overlapping++;
                }
            }
        }

        return new ShellNesting(depth, overlapping);

        bool Contains(int outer, int inner) =>
            bounds[outer].Contains(bounds[inner])
            && SolidQueries.ContainsWithoutCrossing(shells[outer], trees[outer].Value, shrunk[inner].Value, shrunkTrees[inner].Value);
    }
}
