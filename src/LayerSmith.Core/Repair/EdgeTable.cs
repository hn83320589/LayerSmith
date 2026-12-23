using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>
/// 半邊配對表。半邊編號 = 三角形 × 3 + 邊序（0：A→B、1：B→C、2：C→A）。
/// </summary>
public sealed class EdgeTable
{
    /// <summary>只有一個三角形使用的邊。</summary>
    public const int Boundary = -1;

    /// <summary>三個以上三角形共用的邊。</summary>
    public const int NonManifold = -2;

    private readonly ulong[] _sortedKeys;

    private EdgeTable(int[] mate, ulong[] sortedKeys, List<int> boundary, List<int> nonManifold)
    {
        Mate = mate;
        _sortedKeys = sortedKeys;
        BoundaryHalfEdges = boundary;
        NonManifoldEdges = nonManifold;
    }

    /// <summary>每個半邊的另一半，或 <see cref="Boundary"/>、<see cref="NonManifold"/>。</summary>
    public int[] Mate { get; }

    public IReadOnlyList<int> BoundaryHalfEdges { get; }

    /// <summary>每條非流形邊取一個代表半邊。</summary>
    public IReadOnlyList<int> NonManifoldEdges { get; }

    public bool ContainsEdge(int a, int b) => Array.BinarySearch(_sortedKeys, Key(a, b)) >= 0;

    public static (int From, int To) Ends(Triangle[] triangles, int halfEdge)
    {
        var t = triangles[halfEdge / 3];
        return (halfEdge % 3) switch
        {
            0 => (t.A, t.B),
            1 => (t.B, t.C),
            _ => (t.C, t.A),
        };
    }

    public static int Next(int halfEdge) => halfEdge % 3 == 2 ? halfEdge - 2 : halfEdge + 1;

    public static EdgeTable Build(Triangle[] triangles)
    {
        int count = triangles.Length * 3;
        var keys = new ulong[count];
        var halfEdges = new int[count];
        for (int h = 0; h < count; h++)
        {
            var (from, to) = Ends(triangles, h);
            keys[h] = Key(from, to);
            halfEdges[h] = h;
        }

        Array.Sort(keys, halfEdges);
        var mate = new int[count];
        var boundary = new List<int>();
        var nonManifold = new List<int>();
        for (int start = 0; start < count;)
        {
            int end = start + 1;
            while (end < count && keys[end] == keys[start])
            {
                end++;
            }

            switch (end - start)
            {
                case 1:
                    mate[halfEdges[start]] = Boundary;
                    boundary.Add(halfEdges[start]);
                    break;
                case 2:
                    mate[halfEdges[start]] = halfEdges[start + 1];
                    mate[halfEdges[start + 1]] = halfEdges[start];
                    break;
                default:
                    int representative = int.MaxValue;
                    for (int i = start; i < end; i++)
                    {
                        mate[halfEdges[i]] = NonManifold;
                        representative = Math.Min(representative, halfEdges[i]);
                    }

                    nonManifold.Add(representative);
                    break;
            }

            start = end;
        }

        boundary.Sort();
        nonManifold.Sort();
        return new EdgeTable(mate, keys, boundary, nonManifold);
    }

    private static ulong Key(int a, int b) => a < b ? ((ulong)(uint)a << 32) | (uint)b : ((ulong)(uint)b << 32) | (uint)a;
}
