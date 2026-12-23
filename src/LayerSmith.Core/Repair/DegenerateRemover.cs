using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>
/// 移除退化三角形。頂點重複者直接刪除；三點共線者先以中間頂點把長邊另一側的
/// 三角形一分為二再刪除，否則會留下面積為零的破洞。
/// </summary>
internal static class DegenerateRemover
{
    /// <summary>三角形最短的高低於此值即視為共線。</summary>
    private const double CollinearHeightMm = 1e-6;

    public static List<Triangle> Remove(Vec3[] vertices, IReadOnlyList<Triangle> source, List<Triangle> removed)
    {
        var triangles = new List<Triangle>(source.Count);
        bool anyCollinear = false;
        foreach (var t in source)
        {
            if (t.A == t.B || t.B == t.C || t.C == t.A)
            {
                removed.Add(t);
                continue;
            }

            triangles.Add(t);
            anyCollinear |= IsCollinear(vertices, t);
        }

        return anyCollinear ? RemoveCollinear(vertices, triangles, removed) : triangles;
    }

    public static bool IsCollinear(Vec3[] vertices, Triangle t)
    {
        Vec3 a = vertices[t.A], b = vertices[t.B], c = vertices[t.C];
        double longest = Math.Max((b - a).LengthSquared, Math.Max((c - b).LengthSquared, (a - c).LengthSquared));
        return Vec3.Cross(b - a, c - a).LengthSquared <= CollinearHeightMm * CollinearHeightMm * longest;
    }

    private static List<Triangle> RemoveCollinear(Vec3[] vertices, List<Triangle> triangles, List<Triangle> removed)
    {
        var alive = Enumerable.Repeat(true, triangles.Count).ToList();
        var users = new Dictionary<(int, int), List<int>>();
        var queue = new Queue<int>();
        for (int i = 0; i < triangles.Count; i++)
        {
            Register(i);
            if (IsCollinear(vertices, triangles[i]))
            {
                queue.Enqueue(i);
                removed.Add(triangles[i]);
            }
        }

        // 每次分割都把長邊縮短，理論上必會結束；上限只是防止浮點誤差造成的循環。
        int splitsLeft = queue.Count * 16;
        while (queue.TryDequeue(out int i))
        {
            if (!alive[i])
            {
                continue;
            }

            var (a, middle, c) = LongestEdge(vertices, triangles[i]);
            Unregister(i);
            var neighbors = users.GetValueOrDefault(Key(a, c));
            if (neighbors is not { Count: 1 })
            {
                continue;
            }

            int neighbor = neighbors[0];
            var n = triangles[neighbor];
            if (n.A == middle || n.B == middle || n.C == middle)
            {
                Unregister(neighbor); // 兩個共線三角形互相重疊，一併移除。
                continue;
            }

            if (splitsLeft-- <= 0)
            {
                continue;
            }

            Unregister(neighbor);
            Add(Replace(n, a, middle));
            Add(Replace(n, c, middle));
        }

        return [.. triangles.Where((_, i) => alive[i])];

        void Add(Triangle t)
        {
            triangles.Add(t);
            alive.Add(true);
            Register(triangles.Count - 1);
            if (IsCollinear(vertices, t))
            {
                queue.Enqueue(triangles.Count - 1);
            }
        }

        void Register(int index)
        {
            foreach (var key in Keys(triangles[index]))
            {
                if (!users.TryGetValue(key, out var list))
                {
                    users.Add(key, list = new List<int>(2));
                }

                list.Add(index);
            }
        }

        void Unregister(int index)
        {
            alive[index] = false;
            foreach (var key in Keys(triangles[index]))
            {
                users[key].Remove(index);
            }
        }
    }

    private static (int, int)[] Keys(Triangle t) => [Key(t.A, t.B), Key(t.B, t.C), Key(t.C, t.A)];

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    private static (int From, int Middle, int To) LongestEdge(Vec3[] v, Triangle t)
    {
        double ab = (v[t.B] - v[t.A]).LengthSquared, bc = (v[t.C] - v[t.B]).LengthSquared, ca = (v[t.A] - v[t.C]).LengthSquared;
        return ab >= bc && ab >= ca ? (t.A, t.C, t.B) : bc >= ca ? (t.B, t.A, t.C) : (t.C, t.B, t.A);
    }

    private static Triangle Replace(Triangle t, int from, int to) =>
        new(t.A == from ? to : t.A, t.B == from ? to : t.B, t.C == from ? to : t.C);
}
