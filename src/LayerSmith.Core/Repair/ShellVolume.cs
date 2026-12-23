using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

/// <summary>
/// 一個殼的有號體積。有破洞時，先把每個破洞的邊界虛擬封到自己的中心再計算；
/// 不封的話，結果會隨原點位置改變，連正負號都不可靠。
/// </summary>
internal readonly record struct ShellVolume(double Signed, double Area, bool IsClosed)
{
    /// <summary>平均厚度小於頂點合併容許值：只是一片面，沒有包住任何空間。</summary>
    public bool IsFlat => Math.Abs(Signed) <= Area * MeshRepairer.WeldToleranceMm;

    public static ShellVolume[] Compute(
        Vec3[] vertices, Triangle[] triangles, EdgeTable edges, ShellBuilder shells, List<HoleFiller.Hole> holes)
    {
        var origin = new Vec3?[shells.ShellCount];
        var volume = new double[shells.ShellCount];
        var area = new double[shells.ShellCount];
        var closed = Enumerable.Repeat(true, shells.ShellCount).ToArray();
        for (int i = 0; i < triangles.Length; i++)
        {
            int shell = shells.ShellOf[i];
            Vec3 a = vertices[triangles[i].A], b = vertices[triangles[i].B], c = vertices[triangles[i].C];
            Add(shell, a, b, c);
            area[shell] += Vec3.Cross(b - a, c - a).Length / 2;
            closed[shell] &= edges.Mate[i * 3] >= 0 && edges.Mate[i * 3 + 1] >= 0 && edges.Mate[i * 3 + 2] >= 0;
        }

        foreach (var hole in holes.Where(h => h.IsClosed))
        {
            int shell = shells.ShellOf[hole.HalfEdges[0] / 3];
            var center = new Vec3(0, 0, 0);
            foreach (int v in hole.Loop)
            {
                center += vertices[v] * (1.0 / hole.Loop.Length);
            }

            foreach (int halfEdge in hole.HalfEdges)
            {
                var (from, to) = EdgeTable.Ends(triangles, halfEdge);
                Add(shell, vertices[to], vertices[from], center);
            }
        }

        return [.. volume.Select((v, s) => new ShellVolume(v / 6, area[s], closed[s]))];

        void Add(int shell, Vec3 a, Vec3 b, Vec3 c)
        {
            var o = origin[shell] ??= a; // 以殼上的點為原點，避免遠離原點時損失精度。
            volume[shell] += Vec3.Dot(a - o, Vec3.Cross(b - o, c - o));
        }
    }
}
