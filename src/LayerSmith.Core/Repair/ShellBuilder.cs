using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>以流形邊分割獨立的殼，並讓同一殼內的面方向一致。</summary>
internal sealed class ShellBuilder
{
    public required int[] ShellOf { get; init; }
    public required int ShellCount { get; init; }

    /// <summary>與同殼多數面方向相反、已翻正的三角形。</summary>
    public required List<int> Flipped { get; init; }

    /// <summary>無法統一方向的殼，例如莫比烏斯帶。</summary>
    public required List<int> Unorientable { get; init; }

    public static ShellBuilder MakeConsistent(Triangle[] triangles, EdgeTable edges)
    {
        var shellOf = new int[triangles.Length];
        Array.Fill(shellOf, -1);
        var flip = new bool[triangles.Length];
        var flipped = new List<int>();
        var unorientable = new List<int>();
        var members = new List<int>();
        int shells = 0;

        for (int seed = 0; seed < triangles.Length; seed++)
        {
            if (shellOf[seed] >= 0)
            {
                continue;
            }

            members.Clear();
            members.Add(seed);
            shellOf[seed] = shells;
            int flipCount = 0;
            bool consistent = true;
            for (int i = 0; i < members.Count; i++)
            {
                int t = members[i];
                for (int h = t * 3; h < t * 3 + 3; h++)
                {
                    int mate = edges.Mate[h];
                    if (mate < 0)
                    {
                        continue;
                    }

                    int neighbor = mate / 3;
                    bool sameDirection = EdgeTable.Ends(triangles, h).From == EdgeTable.Ends(triangles, mate).From;
                    bool expected = flip[t] ^ sameDirection;
                    if (shellOf[neighbor] < 0)
                    {
                        shellOf[neighbor] = shells;
                        flip[neighbor] = expected;
                        flipCount += expected ? 1 : 0;
                        members.Add(neighbor);
                    }
                    else if (flip[neighbor] != expected)
                    {
                        consistent = false;
                    }
                }
            }

            if (!consistent)
            {
                unorientable.Add(shells);
            }

            bool flipMinority = flipCount * 2 <= members.Count;
            foreach (int t in members)
            {
                if (flip[t] == flipMinority)
                {
                    flipped.Add(t);
                }
            }

            shells++;
        }

        foreach (int t in flipped)
        {
            triangles[t] = triangles[t].Flipped();
        }

        return new ShellBuilder { ShellOf = shellOf, ShellCount = shells, Flipped = flipped, Unorientable = unorientable };
    }

    /// <summary>把指定的殼兩兩合併成同一個，重新編號。只在回報無法統一方向的殼之後使用。</summary>
    public ShellBuilder Merge(IEnumerable<(int A, int B)> pairs)
    {
        var parent = Enumerable.Range(0, ShellCount).ToArray();
        foreach (var (a, b) in pairs)
        {
            int x = Root(a), y = Root(b);
            parent[Math.Max(x, y)] = Math.Min(x, y);
        }

        var number = new int[ShellCount];
        int count = 0;
        for (int s = 0; s < ShellCount; s++)
        {
            number[s] = Root(s) == s ? count++ : number[Root(s)];
        }

        return new ShellBuilder
        {
            ShellOf = Array.ConvertAll(ShellOf, s => number[s]),
            ShellCount = count,
            Flipped = Flipped,
            Unorientable = [.. Unorientable.Select(s => number[s]).Distinct()],
        };

        int Root(int s)
        {
            while (parent[s] != s)
            {
                s = parent[s] = parent[parent[s]];
            }

            return s;
        }
    }
}
