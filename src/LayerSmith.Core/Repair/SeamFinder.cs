using LayerSmith.Core.Geometry;
using LayerSmith.Core.Slicing;

namespace LayerSmith.Core.Repair;

/// <summary>
/// 找出沒有縫合的接縫：整圈邊界都貼著其他破洞、且方向相反的破洞。
/// 這種破洞的另一側就是模型的其他面，補面會把模型拆成不相干的碎片，應留給逐層接合。
/// </summary>
internal static class SeamFinder
{
    private const int SamplesPerEdge = 4;

    /// <summary>傳回每個破洞貼著的其他破洞；不是接縫者為 null。</summary>
    public static HashSet<int>?[] Find(Vec3[] vertices, Triangle[] triangles, List<HoleFiller.Hole> holes)
    {
        var result = new HashSet<int>?[holes.Count];
        if (holes.Count < 2)
        {
            return result;
        }

        var segments = new List<Triangle>(); // 以退化三角形表示線段，沿用現有的階層樹。
        var ownerOf = new List<int>();
        for (int h = 0; h < holes.Count; h++)
        {
            foreach (int halfEdge in holes[h].HalfEdges)
            {
                var (from, to) = EdgeTable.Ends(triangles, halfEdge);
                segments.Add(new Triangle(from, to, to));
                ownerOf.Add(h);
            }
        }

        var tree = new TriangleBvh(vertices, [.. segments]);
        for (int h = 0; h < holes.Count; h++)
        {
            // 比接合容許值還小的破洞，補面的誤差也在容許值內，直接補即可。
            if (holes[h].IsClosed && Extent(vertices, holes[h].Loop) > Slicer.MaxJoinableGapMm)
            {
                result[h] = NeighboursAllAround(h);
            }
        }

        return result;

        HashSet<int>? NeighboursAllAround(int hole)
        {
            var neighbours = new HashSet<int>();
            var margin = new Vec3(Slicer.MaxJoinableGapMm, Slicer.MaxJoinableGapMm, Slicer.MaxJoinableGapMm);
            foreach (int halfEdge in holes[hole].HalfEdges)
            {
                var (from, to) = EdgeTable.Ends(triangles, halfEdge);
                Vec3 a = vertices[from], direction = vertices[to] - a;
                for (int i = 0; i < SamplesPerEdge; i++)
                {
                    var p = a + direction * ((i + 0.5) / SamplesPerEdge);
                    bool found = false;
                    foreach (int s in tree.TrianglesIn(new Bounds3(p - margin, p + margin)))
                    {
                        Vec3 c = vertices[segments[s].A], d = vertices[segments[s].B];
                        if (ownerOf[s] != hole && Vec3.Dot(direction, d - c) < 0 && DistanceToSegment(p, c, d) <= Slicer.MaxJoinableGapMm)
                        {
                            neighbours.Add(ownerOf[s]);
                            found = true;
                        }
                    }

                    if (!found)
                    {
                        return null;
                    }
                }
            }

            return neighbours;
        }
    }

    private static double Extent(Vec3[] vertices, int[] loop)
    {
        var bounds = Bounds3.Empty;
        foreach (int v in loop)
        {
            bounds = bounds.Include(vertices[v]);
        }

        return bounds.Size.Length;
    }

    private static double DistanceToSegment(Vec3 p, Vec3 a, Vec3 b)
    {
        var ab = b - a;
        double t = Math.Clamp(Vec3.Dot(p - a, ab) / ab.LengthSquared, 0, 1);
        return (a + ab * t - p).Length;
    }
}
