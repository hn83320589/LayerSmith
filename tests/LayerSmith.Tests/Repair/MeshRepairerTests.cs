using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Repair;
using LayerSmith.Reference;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Repair;

public class MeshRepairerTests
{
    private static Mesh Remove(Mesh mesh, params int[] triangles) =>
        new(mesh.Vertices, mesh.Triangles.Where((_, i) => !triangles.Contains(i)).ToArray());

    private static Mesh Flip(Mesh mesh, params int[] triangles) =>
        new(mesh.Vertices, mesh.Triangles.Select((t, i) => triangles.Contains(i) ? t.Flipped() : t).ToArray());

    private static MeshIssue Issue(RepairedModel model, IssueKind kind) => Assert.Single(model.Report.Issues, i => i.Kind == kind);

    private static void AssertClosed(RepairedModel model)
    {
        var edges = EdgeTable.Build(model.Mesh.Triangles);
        Assert.Empty(edges.BoundaryHalfEdges);
        Assert.Empty(edges.NonManifoldEdges);
        for (int h = 0; h < edges.Mate.Length; h++)
        {
            Assert.Equal(EdgeTable.Ends(model.Mesh.Triangles, h).From, EdgeTable.Ends(model.Mesh.Triangles, edges.Mate[h]).To);
        }
    }

    [Fact]
    public void CleanModel_HasNoIssues()
    {
        var model = MeshRepairer.Repair(ModelFactory.Cube(20));
        Assert.Empty(model.Report.Issues);
        Assert.Equal(1, model.Report.Shells);
        Assert.Equal(8000, model.Volume, 9);
    }

    [Fact]
    public void Soup_IsWeldedToSharedVertices()
    {
        var model = MeshRepairer.Repair(RandomShapes.Explode(ModelFactory.Cube(20)));
        Assert.Equal(8, model.Mesh.Vertices.Length);
        Assert.Equal(28, model.Report.MergedVertices);
        Assert.Equal(IssueStatus.Fixed, Issue(model, IssueKind.DuplicateVertices).Status);
        AssertClosed(model);
    }

    [Theory]
    [InlineData(0.0009, 8)]
    [InlineData(0.0011, 9)]
    public void Weld_UsesOneMicronTolerance(double gap, int expectedVertices)
    {
        var cube = RandomShapes.Explode(ModelFactory.Cube(20));
        var vertices = cube.Vertices.ToArray();
        vertices[0] += new Vec3(-gap, 0, 0); // 移動其中一個三角形的頂點。
        var (welded, _) = VertexWelder.Weld(vertices, MeshRepairer.WeldToleranceMm);
        Assert.Equal(expectedVertices, welded.Length);
    }

    [Fact]
    public void Weld_DoesNotChainThroughFineMeshes()
    {
        var line = Enumerable.Range(0, 100).Select(i => new Vec3(i * 0.0008, 0, 0)).ToArray();
        var (welded, map) = VertexWelder.Weld(line, 0.001);
        Assert.Equal(50, welded.Length);
        Assert.All(Enumerable.Range(0, 100), i => Assert.True((welded[map[i]] - line[i]).Length <= 0.001));
    }

    [Fact]
    public void Weld_MergesAcrossNegativeAndPositiveCells()
    {
        var (welded, _) = VertexWelder.Weld([new(-0.0004, 0, 0), new(0.0004, 0, 0), new(0, -0.0, 0)], 0.001);
        Assert.Single(welded);
    }

    [Fact]
    public void DegenerateTriangles_WithRepeatedVertices_AreRemoved()
    {
        var cube = ModelFactory.Cube(20);
        var mesh = new Mesh(cube.Vertices, [.. cube.Triangles, new(0, 0, 1), new(3, 3, 3), new(5, 2, 5)]);
        var model = MeshRepairer.Repair(mesh);
        Assert.Equal(3, model.Report.DegenerateTriangles);
        Assert.Equal(12, model.Mesh.Triangles.Length);
        AssertClosed(model);
    }

    [Fact]
    public void CollinearTriangle_IsRemovedWithoutOpeningAHole()
    {
        // 在方塊底面對角線 0–3 上插入中點，並以共線三角形銜接。
        var cube = ModelFactory.Cube(20);
        Vec3[] vertices = [.. cube.Vertices, new(10, 10, 0)];
        Triangle[] triangles = [new(0, 2, 8), new(8, 2, 3), new(0, 8, 3), .. cube.Triangles[1..]];
        var model = MeshRepairer.Repair(new Mesh(vertices, triangles));
        Assert.Equal(1, model.Report.DegenerateTriangles);
        Assert.Equal(0, model.Report.Holes);
        Assert.Equal(8000, model.Volume, 9);
        Assert.DoesNotContain(model.Mesh.Triangles, t => DegenerateRemover.IsCollinear(model.Mesh.Vertices, t));
        AssertClosed(model);
    }

    [Theory]
    [InlineData(new[] { 0 }, 1)]
    [InlineData(new[] { 0, 1 }, 1)]
    [InlineData(new[] { 0, 2 }, 2)]
    [InlineData(new[] { 0, 1, 2, 3 }, 2)]
    public void Holes_AreCountedAndFilled(int[] removed, int expectedHoles)
    {
        var model = MeshRepairer.Repair(Remove(ModelFactory.Cube(20), removed));
        Assert.Equal(expectedHoles, model.Report.Holes);
        Assert.Equal(expectedHoles, model.Report.FilledHoles);
        Assert.False(model.Report.HasUnfixedIssues);
        Assert.Equal(8000, model.Volume, 9);
        Assert.Equal(expectedHoles, Issue(model, IssueKind.Hole).Locations.Count);
        AssertClosed(model);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void HoleSize_LimitIsOneHundredEdges(int segments, bool filled)
    {
        var sphere = ModelFactory.Sphere(10, segments, 10);
        var top = Enumerable.Range(0, sphere.Triangles.Length)
            .Where(i => new[] { sphere.Triangles[i].A, sphere.Triangles[i].B, sphere.Triangles[i].C }.Contains(sphere.Vertices.Length - 1)).ToArray();
        var model = MeshRepairer.Repair(Remove(sphere, top));
        Assert.Equal(1, model.Report.Holes);
        Assert.Equal(filled ? 1 : 0, model.Report.FilledHoles);
        Assert.Equal(!filled, model.Report.HasUnfixedIssues);
        Assert.Equal(filled, model.Shells[0].IsClosed);
        if (!filled)
        {
            var issue = Issue(model, IssueKind.Hole);
            Assert.Contains("101", issue.Message);
            Assert.Equal(102, Assert.Single(issue.Locations).Length);
        }
    }

    [Fact]
    public void ConcavePlanarHole_IsFilledInsideItsOutline()
    {
        var t = ModelFactory.TCantilever();
        var front = Enumerable.Range(0, t.Triangles.Length)
            .Where(i => new[] { t.Triangles[i].A, t.Triangles[i].B, t.Triangles[i].C }.All(v => t.Vertices[v].Y == 0)).ToArray();
        var model = MeshRepairer.Repair(Remove(t, front));
        Assert.Equal(1, model.Report.FilledHoles);
        Assert.Equal(t.SignedVolume(), model.Volume, 6);
        double area = model.Mesh.Triangles.Where(x => new[] { x.A, x.B, x.C }.All(v => model.Mesh.Vertices[v].Y == 0))
            .Sum(x => Vec3.Cross(model.Mesh.Vertices[x.B] - model.Mesh.Vertices[x.A], model.Mesh.Vertices[x.C] - model.Mesh.Vertices[x.A]).Length / 2);
        Assert.Equal(400, area, 9);
    }

    [Fact]
    public void NonPlanarHole_IsClosed()
    {
        var sphere = ModelFactory.Sphere(10, 24, 12);
        var model = MeshRepairer.Repair(Remove(sphere, [.. Enumerable.Range(100, 6)]));
        Assert.Equal(model.Report.Holes, model.Report.FilledHoles);
        AssertClosed(model);
        MeshExtensions.AssertRelative(sphere.SignedVolume(), model.Volume, 0.03);
    }

    [Fact]
    public void NonManifoldEdge_IsReportedButNotModified()
    {
        // 兩個方塊只共用一條邊。
        var mesh = ModelFactory.Combine(ModelFactory.Cube(10), ModelFactory.Box(new Vec3(10, 10, 0), new Vec3(20, 20, 10)));
        var model = MeshRepairer.Repair(mesh);
        Assert.Equal(1, model.Report.NonManifoldEdges);
        Assert.Equal(24, model.Mesh.Triangles.Length);
        Assert.Equal(2, model.Report.Shells);
        var issue = Issue(model, IssueKind.NonManifoldEdges);
        Assert.Equal(IssueStatus.NotFixed, issue.Status);
        Assert.Equal(2, Assert.Single(issue.Locations).Length);
        Assert.Equal(2000, model.Volume, 9);
    }

    [Fact]
    public void ExtraFin_MakesThreeFacedEdge()
    {
        var cube = ModelFactory.Cube(10);
        var mesh = new Mesh([.. cube.Vertices, new(-5, -5, 5)], [.. cube.Triangles, new(0, 4, 8)]);
        var report = MeshRepairer.Repair(mesh).Report;
        Assert.Equal(1, report.NonManifoldEdges);
        Assert.True(report.HasUnfixedIssues);
    }

    [Theory]
    [InlineData(new[] { 3 }, 1)]
    [InlineData(new[] { 0, 5, 7 }, 3)]
    [InlineData(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, 3)]
    public void InconsistentTriangles_AreCountedAsTheMinority(int[] flipped, int expected)
    {
        var model = MeshRepairer.Repair(Flip(ModelFactory.Cube(20), flipped));
        Assert.Equal(expected, model.Report.InconsistentTriangles);
        Assert.Equal(8000, model.Volume, 9);
        AssertClosed(model);
    }

    [Fact]
    public void FullyInvertedModel_IsTurnedOutward()
    {
        var model = MeshRepairer.Repair(ModelFactory.Inverted(ModelFactory.Cube(20)));
        Assert.Equal(0, model.Report.InconsistentTriangles);
        Assert.Equal(1, Issue(model, IssueKind.InvertedShell).Count);
        Assert.Equal(8000, model.Mesh.SignedVolume(), 9);
    }

    [Fact]
    public void MobiusStrip_IsReportedAsUnorientable()
    {
        const int n = 24;
        var vertices = Enumerable.Range(0, n * 2).Select(i =>
        {
            double a = 2 * Math.PI * (i / 2) / n, w = i % 2 == 0 ? -2 : 2;
            return new Vec3((10 + w * Math.Cos(a / 2)) * Math.Cos(a), (10 + w * Math.Cos(a / 2)) * Math.Sin(a), w * Math.Sin(a / 2));
        }).ToArray();
        var triangles = new List<Triangle>();
        for (int i = 0; i < n; i++)
        {
            int a = i * 2, b = i * 2 + 1, c = i + 1 < n ? a + 2 : 1, d = i + 1 < n ? b + 2 : 0;
            triangles.Add(new(a, c, d));
            triangles.Add(new(a, d, b));
        }

        var report = MeshRepairer.Repair(new Mesh(vertices, [.. triangles])).Report;
        Assert.Contains(report.Issues, i => i.Kind == IssueKind.UnorientableShell && i.Status == IssueStatus.NotFixed);
    }

    [Fact]
    public void NestedShells_AlternateBetweenSolidAndCavity()
    {
        // 全部面朝外輸入，由程式依深度決定方向。
        var mesh = ModelFactory.Combine(
            ModelFactory.Cube(40),
            ModelFactory.Box(new(5, 5, 5), new(35, 35, 35)),
            ModelFactory.Box(new(10, 10, 10), new(30, 30, 30)),
            ModelFactory.Box(new(15, 15, 15), new(25, 25, 25)));
        var model = MeshRepairer.Repair(mesh);
        Assert.Equal([0, 1, 2, 3], model.Shells.Select(s => s.Depth));
        Assert.Equal(2, model.Report.Cavities);
        Assert.Equal(64000 - 27000 + 8000 - 1000, model.Volume, 6);
        Assert.Equal(IssueStatus.Information, Issue(model, IssueKind.CavityShell).Status);
    }

    [Fact]
    public void CavityTouchingTheOuterSurface_IsStillACavity()
    {
        var mesh = ModelFactory.Combine(ModelFactory.Cube(20), ModelFactory.Box(new(5, 5, 0), new(15, 15, 10)));
        var model = MeshRepairer.Repair(mesh);
        Assert.Equal(1, model.Report.Cavities);
        Assert.Equal(7000, model.Volume, 6);
    }

    [Theory]
    [InlineData(10, 10, 0, 1)] // 頂底面共平面的重疊
    [InlineData(3, 7, 2, 1)]
    [InlineData(20, 0, 0, 0)] // 只有側面接觸
    [InlineData(20, 5, 0, 0)]
    [InlineData(25, 0, 0, 0)]
    public void OverlappingShells_AreDistinguishedFromTouching(double x, double y, double z, int expected)
    {
        var mesh = ModelFactory.Combine(RandomShapes.Explode(ModelFactory.Cube(20)), ModelFactory.Box(new(x, y, z), new(x + 20, y + 20, z + 20)));
        var model = MeshRepairer.Repair(mesh);
        Assert.Equal(expected, model.Report.Issues.Count(i => i.Kind == IssueKind.OverlappingShells));
        Assert.All(model.Shells, s => Assert.False(s.IsCavity));
    }

    [Fact]
    public void ManyShells_AreCounted()
    {
        var model = MeshRepairer.Repair(ModelFactory.Islands());
        Assert.Equal(10, model.Report.Shells);
        Assert.Equal(9, Issue(model, IssueKind.OverlappingShells).Count);
    }

    [Fact]
    public void AllDegenerateModel_IsRejected() => Assert.Throws<ModelFormatException>(() =>
        MeshRepairer.Repair(new Mesh([new(0, 0, 0), new(1, 0, 0)], [new(0, 1, 1)])));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(1e30)]
    public void InvalidCoordinates_AreRejected(double value)
    {
        var cube = ModelFactory.Cube(1);
        Assert.Throws<ArgumentException>(() => MeshRepairer.Repair(new Mesh([.. cube.Vertices[..7], new(value, 0, 0)], cube.Triangles)));
    }

    [Fact]
    public void EdgeIds_AreSharedByNeighbours()
    {
        var model = MeshRepairer.Repair(ModelFactory.Cube(20));
        Assert.All(model.EdgeIds.GroupBy(id => id), g => Assert.Equal(2, g.Count()));
    }

    [Fact]
    public void Cancellation_IsHonoured() => Assert.Throws<OperationCanceledException>(() =>
        MeshRepairer.Repair(ModelFactory.Cube(1), new CancellationToken(canceled: true)));
}

public class RepairPropertyTests
{
    [Fact]
    public void FlippedTriangles_AreRestoredToOriginalVolume() => Property.Check(401, 150, random =>
    {
        var original = RandomShapes.Solid(random);
        var model = MeshRepairer.Repair(RandomShapes.Explode(RandomShapes.FlipSome(original, random)));
        MeshExtensions.AssertRelative(ReferenceGeometry.Volume(original.ToSoup()), ReferenceGeometry.Volume(model.Mesh.ToSoup()), 1e-9);
        MeshExtensions.AssertRelative(ReferenceGeometry.Volume(original.ToSoup()), model.Volume, 1e-9);
    });

    [Fact]
    public void FlippedTriangles_KeepCavitiesAsCavities() => Property.Check(402, 100, random =>
    {
        var original = RandomShapes.BlobWithCavity(random);
        var model = MeshRepairer.Repair(RandomShapes.Explode(RandomShapes.FlipSome(original, random)));
        Assert.Equal(2, model.Report.Shells);
        Assert.Equal([0, 1], model.Shells.Select(s => s.Depth).Order());
        Assert.True(model.Shells.Single(s => s.IsCavity).SignedVolume < 0);
        MeshExtensions.AssertRelative(ReferenceGeometry.Volume(original.ToSoup()), ReferenceGeometry.Volume(model.Mesh.ToSoup()), 1e-9);
    });

    [Fact]
    public void RandomHoles_AreClosedOrReported() => Property.Check(403, 100, random =>
    {
        var mesh = RandomShapes.Solid(random);
        var kept = mesh.Triangles.Where(_ => random.NextDouble() > 0.05).ToArray();
        if (kept.Length == 0)
        {
            return;
        }

        var model = MeshRepairer.Repair(new Mesh(mesh.Vertices, kept));
        var edges = EdgeTable.Build(model.Mesh.Triangles);
        bool reported = model.Report.Issues.Any(i => i.Kind == IssueKind.Hole && i.Status == IssueStatus.NotFixed);
        Assert.True(reported || edges.BoundaryHalfEdges.Count == 0, "仍有開口但沒有回報");
    });
}

public class TriangleBvhTests
{
    [Fact]
    public void Raycast_MatchesBruteForce() => Property.Check(404, 60, random =>
    {
        var mesh = RandomShapes.Blob(random);
        var tree = new TriangleBvh(mesh);
        var origin = new Vec3(random.Range(-60, 60), random.Range(-60, 60), 80);
        var direction = (new Vec3(random.Range(-15, 15), random.Range(-15, 15), 0) - origin).Normalized();
        double brute = double.PositiveInfinity;
        for (int i = 0; i < mesh.Triangles.Length; i++)
        {
            var single = new TriangleBvh(mesh.Vertices, [mesh.Triangles[i]]).Raycast(origin, direction);
            brute = Math.Min(brute, single?.Distance ?? double.PositiveInfinity);
        }

        Assert.Equal(brute, tree.Raycast(origin, direction)?.Distance ?? double.PositiveInfinity);
    });

    [Fact]
    public void Raycast_FindsTopFaceOfCube()
    {
        var hit = new TriangleBvh(ModelFactory.Cube(20)).Raycast(new Vec3(5, 7, 50), new Vec3(0, 0, -1));
        Assert.Equal(new Vec3(5, 7, 20), hit!.Value.Point);
        Assert.Null(new TriangleBvh(ModelFactory.Cube(20)).Raycast(new Vec3(50, 7, 50), new Vec3(0, 0, -1)));
    }

    [Theory]
    [InlineData(10, 10, 10, 1)]
    [InlineData(30, 10, 10, 0)]
    public void WindingNumber_TellsInsideFromOutside(double x, double y, double z, double expected)
    {
        var cube = ModelFactory.Cube(20);
        Assert.Equal(expected, SolidQueries.WindingNumber(cube.Vertices, cube.Triangles, new Vec3(x, y, z)), 9);
    }
}
