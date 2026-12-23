using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;

namespace LayerSmith.Core.Repair;

/// <summary>檢查並修復網格，逐項記錄修了什麼、哪些修不了。</summary>
public static class MeshRepairer
{
    public const double WeldToleranceMm = 0.001;
    public const int MaxFillableHoleEdges = 100;

    private const int MaxLocationsPerIssue = 2000;

    public static RepairedModel Repair(Mesh source, CancellationToken cancellation = default)
    {
        if (!source.Vertices.All(v => v.IsWithin(ModelImporter.MaxCoordinateMm)))
        {
            throw new ArgumentException($"模型座標無效，或超過 {ModelImporter.MaxCoordinateMm} mm。", nameof(source));
        }

        var issues = new List<MeshIssue>();
        var (vertices, map) = VertexWelder.Weld(source.Vertices, WeldToleranceMm);
        int merged = source.Vertices.Length - vertices.Length;
        if (merged > 0)
        {
            issues.Add(new(IssueKind.DuplicateVertices, IssueStatus.Fixed, merged, $"合併了 {merged} 個重複的頂點。", []));
        }

        cancellation.ThrowIfCancellationRequested();
        var degenerate = new List<Triangle>();
        var mapped = Array.ConvertAll(source.Triangles, t => new Triangle(map[t.A], map[t.B], map[t.C]));
        var triangles = DegenerateRemover.Remove(vertices, mapped, degenerate).ToArray();
        if (degenerate.Count > 0)
        {
            issues.Add(new(IssueKind.DegenerateTriangles, IssueStatus.Fixed, degenerate.Count,
                $"移除了 {degenerate.Count} 個沒有面積的三角形。", Outlines(vertices, degenerate)));
        }

        if (triangles.Length == 0)
        {
            throw new InvalidOperationException("模型移除退化三角形後沒有剩下任何面。");
        }

        cancellation.ThrowIfCancellationRequested();
        var edges = EdgeTable.Build(triangles);
        int nonManifold = edges.NonManifoldEdges.Count;
        if (nonManifold > 0)
        {
            issues.Add(new(IssueKind.NonManifoldEdges, IssueStatus.NotFixed, nonManifold,
                $"有 {nonManifold} 條邊被三個以上的面共用，無法判斷哪一側是實體；程式不會自動修改。",
                Segments(vertices, triangles, edges.NonManifoldEdges)));
        }

        var shells = ShellBuilder.MakeConsistent(triangles, edges);
        int inconsistent = shells.Flipped.Count;
        if (inconsistent > 0)
        {
            issues.Add(new(IssueKind.InconsistentOrientation, IssueStatus.Fixed, inconsistent,
                $"翻正了 {inconsistent} 個內外相反的面。", Outlines(vertices, shells.Flipped.Select(t => triangles[t]))));
            edges = EdgeTable.Build(triangles);
        }

        if (shells.Unorientable.Count > 0)
        {
            var bad = shells.Unorientable.ToHashSet();
            issues.Add(new(IssueKind.UnorientableShell, IssueStatus.NotFixed, bad.Count,
                $"有 {bad.Count} 個部分無法區分內外（類似扭轉一圈的紙帶），無法修復。",
                Outlines(vertices, triangles.Where((_, i) => bad.Contains(shells.ShellOf[i])))));
        }

        cancellation.ThrowIfCancellationRequested();
        var (holes, filled) = FillHoles(vertices, ref triangles, ref edges, ref shells, issues, cancellation);

        cancellation.ThrowIfCancellationRequested();
        var shellInfo = OrientByNesting(vertices, triangles, edges, shells, issues, out bool anyFlipped);
        if (anyFlipped)
        {
            edges = EdgeTable.Build(triangles);
        }

        var edgeIds = new int[edges.Mate.Length];
        for (int h = 0; h < edgeIds.Length; h++)
        {
            edgeIds[h] = edges.Mate[h] >= 0 ? Math.Min(h, edges.Mate[h]) : h;
        }

        return new RepairedModel(new Mesh(vertices, triangles), shells.ShellOf, shellInfo, edgeIds, new RepairReport
        {
            MergedVertices = merged,
            DegenerateTriangles = degenerate.Count,
            InconsistentTriangles = inconsistent,
            Holes = holes,
            FilledHoles = filled,
            NonManifoldEdges = nonManifold,
            Shells = shellInfo.Length,
            Cavities = shellInfo.Count(s => s.IsCavity),
            Issues = issues,
        });
    }

    private static (int Holes, int Filled) FillHoles(
        Vec3[] vertices, ref Triangle[] triangles, ref EdgeTable edges, ref ShellBuilder shells,
        List<MeshIssue> issues, CancellationToken cancellation)
    {
        var holes = HoleFiller.FindHoles(triangles, edges);
        var added = new List<Triangle>();
        var fixedLoops = new List<Vec3[]>();
        foreach (var hole in holes)
        {
            cancellation.ThrowIfCancellationRequested();
            var outline = hole.Loop.Append(hole.Loop[0]).Select(v => vertices[v]).ToArray();
            string? reason =
                !hole.IsClosed ? "邊界碰到被多個面共用的邊"
                : hole.Loop.Length > MaxFillableHoleEdges ? $"邊界有 {hole.Loop.Length} 條邊，超過自動補面上限 {MaxFillableHoleEdges} 條"
                : null;
            if (reason is null)
            {
                var patch = HoleFiller.Fill(vertices, edges, hole.Loop);
                if (patch is not null)
                {
                    added.AddRange(patch);
                    fixedLoops.Add(outline);
                    continue;
                }

                reason = "找不到不與既有面衝突的補法";
            }

            issues.Add(new(IssueKind.Hole, IssueStatus.NotFixed, 1, $"有 1 個破洞無法修復：{reason}。", [outline]));
        }

        if (fixedLoops.Count > 0)
        {
            issues.Add(new(IssueKind.Hole, IssueStatus.Fixed, fixedLoops.Count, $"補好了 {fixedLoops.Count} 個破洞。", fixedLoops));
            triangles = [.. DegenerateRemover.Remove(vertices, [.. triangles, .. added], [])];
            edges = EdgeTable.Build(triangles);
            shells = ShellBuilder.MakeConsistent(triangles, edges);
            edges = shells.Flipped.Count > 0 ? EdgeTable.Build(triangles) : edges;
        }

        return (holes.Count, fixedLoops.Count);
    }

    /// <summary>依巢狀深度決定每個殼的方向：偶數層體積為正，奇數層為負。</summary>
    private static Shell[] OrientByNesting(
        Vec3[] vertices, Triangle[] triangles, EdgeTable edges, ShellBuilder shells, List<MeshIssue> issues, out bool anyFlipped)
    {
        int count = shells.ShellCount;
        var members = Enumerable.Range(0, count).Select(_ => new List<Triangle>()).ToArray();
        var closed = Enumerable.Repeat(true, count).ToArray();
        for (int t = 0; t < triangles.Length; t++)
        {
            int shell = shells.ShellOf[t];
            members[shell].Add(triangles[t]);
            closed[shell] &= edges.Mate[t * 3] >= 0 && edges.Mate[t * 3 + 1] >= 0 && edges.Mate[t * 3 + 2] >= 0;
        }

        var meshes = Array.ConvertAll(members, m => Compact(vertices, m));
        var nesting = ShellNesting.Compute(meshes);
        var result = new Shell[count];
        var invert = new bool[count];
        int inverted = 0;
        for (int s = 0; s < count; s++)
        {
            double volume = meshes[s].SignedVolume();
            invert[s] = volume != 0 && volume > 0 == (nesting.Depth[s] % 2 == 1);
            inverted += invert[s] ? 1 : 0;
            result[s] = new Shell(members[s].Count, nesting.Depth[s], closed[s], invert[s] ? -volume : volume);
        }

        anyFlipped = inverted > 0;
        if (anyFlipped)
        {
            issues.Add(new(IssueKind.InvertedShell, IssueStatus.Fixed, inverted, $"翻正了 {inverted} 個整體內外相反的部分。", []));
            for (int t = 0; t < triangles.Length; t++)
            {
                if (invert[shells.ShellOf[t]])
                {
                    triangles[t] = triangles[t].Flipped();
                }
            }
        }

        if (count > 1)
        {
            issues.Add(new(IssueKind.MultipleShells, IssueStatus.Information, count, $"模型由 {count} 個獨立的部分組成。", []));
        }

        int cavities = result.Count(s => s.IsCavity);
        if (cavities > 0)
        {
            issues.Add(new(IssueKind.CavityShell, IssueStatus.Information, cavities,
                $"有 {cavities} 個部分完全包在其他部分裡面，判定為內部空腔（不會填滿）。", []));
        }

        if (nesting.OverlappingPairs > 0)
        {
            issues.Add(new(IssueKind.OverlappingShells, IssueStatus.Information, nesting.OverlappingPairs,
                $"有 {nesting.OverlappingPairs} 組部分互相重疊，列印時會合併成一體。", []));
        }

        if (nesting.HasAmbiguousCore)
        {
            issues.Add(new(IssueKind.AmbiguousNesting, IssueStatus.NotFixed, 1,
                "有實體位於兩個互相重疊的空腔之中，該實體不會被列印。", []));
        }

        return result;
    }

    private static Mesh Compact(Vec3[] vertices, List<Triangle> triangles)
    {
        var map = new Dictionary<int, int>(triangles.Count / 2 + 4);
        var used = new List<Vec3>(triangles.Count / 2 + 4);
        var mapped = new Triangle[triangles.Count];
        for (int i = 0; i < mapped.Length; i++)
        {
            var t = triangles[i];
            mapped[i] = new Triangle(Map(t.A), Map(t.B), Map(t.C));
        }

        return new Mesh([.. used], mapped);

        int Map(int index)
        {
            if (!map.TryGetValue(index, out int compact))
            {
                map.Add(index, compact = used.Count);
                used.Add(vertices[index]);
            }

            return compact;
        }
    }

    private static List<Vec3[]> Outlines(Vec3[] vertices, IEnumerable<Triangle> triangles) =>
        [.. triangles.Take(MaxLocationsPerIssue).Select(t => new[] { vertices[t.A], vertices[t.B], vertices[t.C], vertices[t.A] })];

    private static List<Vec3[]> Segments(Vec3[] vertices, Triangle[] triangles, IEnumerable<int> halfEdges) =>
        [.. halfEdges.Take(MaxLocationsPerIssue).Select(h => EdgeTable.Ends(triangles, h)).Select(e => new[] { vertices[e.From], vertices[e.To] })];
}
