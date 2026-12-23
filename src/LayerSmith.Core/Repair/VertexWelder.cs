using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>
/// 合併距離在容許值內的頂點。每個頂點併入既有代表點中最近的一個，
/// 不做連鎖合併，因此任何頂點的位移都不會超過容許值。
/// </summary>
internal static class VertexWelder
{
    public static (Vec3[] Vertices, int[] Map) Weld(Vec3[] source, double tolerance)
    {
        double cell = tolerance * 8;
        var map = new int[source.Length];
        var vertices = new List<Vec3>(source.Length / 4 + 8);
        var next = new List<int>(source.Length / 4 + 8);
        var exact = new Dictionary<Vec3, int>(source.Length / 4 + 8);
        var heads = new Dictionary<(long, long, long), int>(source.Length / 4 + 8);

        for (int i = 0; i < source.Length; i++)
        {
            var p = source[i];
            if (exact.TryGetValue(p, out int index))
            {
                map[i] = index;
                continue;
            }

            index = FindNearest(p);
            if (index < 0)
            {
                index = vertices.Count;
                vertices.Add(p);
                var key = (Cell(p.X), Cell(p.Y), Cell(p.Z));
                next.Add(heads.GetValueOrDefault(key, -1));
                heads[key] = index;
            }

            exact.Add(p, index);
            map[i] = index;
        }

        return ([.. vertices], map);

        long Cell(double value) => (long)Math.Floor(value / cell);

        int FindNearest(Vec3 p)
        {
            int best = -1;
            double bestDistance = tolerance * tolerance;
            for (long x = Cell(p.X - tolerance); x <= Cell(p.X + tolerance); x++)
            {
                for (long y = Cell(p.Y - tolerance); y <= Cell(p.Y + tolerance); y++)
                {
                    for (long z = Cell(p.Z - tolerance); z <= Cell(p.Z + tolerance); z++)
                    {
                        for (int j = heads.GetValueOrDefault((x, y, z), -1); j >= 0; j = next[j])
                        {
                            double distance = (vertices[j] - p).LengthSquared;
                            if (distance < bestDistance || (distance == bestDistance && (best < 0 || j < best)))
                            {
                                (best, bestDistance) = (j, distance);
                            }
                        }
                    }
                }
            }

            return best;
        }
    }
}
