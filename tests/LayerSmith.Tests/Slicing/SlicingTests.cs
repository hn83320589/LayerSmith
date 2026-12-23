using LayerSmith.Core.Geometry;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Slicing;
using LayerSmith.Reference;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Slicing;

public class LayerScheduleTests
{
    [Fact]
    public void TwentyMillimetreModel_HasExactlyNinetyNineLayers()
    {
        var layers = LayerSchedule.Create(20, 0.3, 0.2);
        Assert.Equal(99, layers.Length);
        Assert.Equal(19.9, layers[^1].Top, 9);
    }

    [Fact]
    public void Heights_FollowTheFormula()
    {
        var layers = LayerSchedule.Create(20, 0.3, 0.2);
        Assert.Equal(new LayerInfo(0, 0, 0.3), layers[0]);
        for (int i = 1; i < layers.Length; i++)
        {
            Assert.Equal(0.3 + (i - 1) * 0.2, layers[i].Bottom, 12);
            Assert.Equal(0.3 + i * 0.2, layers[i].Top, 12);
            Assert.Equal(0.3 + (i - 0.5) * 0.2, layers[i].Middle, 12);
        }
    }

    [Theory]
    [InlineData(0.1, 0.3, 0.2, 0)]
    [InlineData(0.15, 0.3, 0.2, 0)] // 中間高度恰等於模型高度，不產生
    [InlineData(0.1500005, 0.3, 0.2, 0)] // 仍在 1e-6 容許值內
    [InlineData(0.151, 0.3, 0.2, 1)]
    [InlineData(0.4, 0.3, 0.2, 1)]
    [InlineData(0.401, 0.3, 0.2, 2)]
    [InlineData(100.1, 0.3, 0.2, 500)]
    [InlineData(10, 0.2, 0.2, 50)]
    public void LayerCount_StopsWhenMiddleReachesTheTop(double height, double first, double layer, int expected) =>
        Assert.Equal(expected, LayerSchedule.Create(height, first, layer).Length);

    [Theory]
    [InlineData(0, 0.2)]
    [InlineData(0.3, 0)]
    [InlineData(-1, 0.2)]
    public void InvalidHeights_AreRejected(double first, double layer) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LayerSchedule.Create(10, first, layer));
}

public class SlicerTests
{
    private static SliceResult SliceAt(Mesh mesh, double z)
    {
        var result = Slicer.SliceAt(MeshRepairer.Repair(mesh), z);
        Assert.Empty(result.OpenGaps);
        return result;
    }

    [Fact]
    public void Cube_GivesOneSquare()
    {
        var region = SliceAt(ModelFactory.Cube(20), 7).Region;
        Assert.Equal(4, Assert.Single(region.Rings).Count);
        Assert.Equal(400, region.AreaMm2, 9);
    }

    [Theory]
    [InlineData(2, 400, 1)]
    [InlineData(10, 300, 2)]
    public void Cavity_BecomesAHole(double z, double area, int rings)
    {
        var region = SliceAt(ModelFactory.HollowCube(), z).Region;
        Assert.Equal(area, region.AreaMm2, 9);
        Assert.Equal(rings, region.Rings.Count);
    }

    [Fact]
    public void IslandInsideACavity_IsSolid()
    {
        var mesh = ModelFactory.Combine(
            ModelFactory.Cube(30), ModelFactory.Box(new(5, 5, 5), new(25, 25, 25)), ModelFactory.Box(new(10, 10, 10), new(20, 20, 20)));
        var region = SliceAt(mesh, 15).Region;
        Assert.Equal(900 - 400 + 100, region.AreaMm2, 9);
        Assert.Equal(2, region.Split().Count);
    }

    [Fact]
    public void OverlappingShells_AreUnited()
    {
        var region = SliceAt(ModelFactory.OverlappingShells(), 5).Region;
        Assert.Equal(700, region.AreaMm2, 9);
        Assert.Single(region.Rings);
    }

    [Fact]
    public void SolidPiercingACavity_FillsOnlyItsOwnSpace()
    {
        // 大方塊含空腔，另一根柱子穿過外牆伸進空腔。
        var mesh = ModelFactory.Combine(ModelFactory.HollowCube(), ModelFactory.Box(new(-5, 8, 8), new(10, 12, 12)));
        Assert.Equal(300 + 5 * 4 + 5 * 4, SliceAt(mesh, 10).Region.AreaMm2, 9);
    }

    [Fact]
    public void SeparateIslands_AreAllFound()
    {
        var region = SliceAt(ModelFactory.Islands(), 5.5).Region;
        Assert.Equal(9 * 64, region.AreaMm2, 9);
        Assert.Equal(9, region.Split().Count);
    }

    [Theory]
    [InlineData(5, 800)] // 水平面：取下方極限
    [InlineData(10, 600)]
    [InlineData(20, 200)]
    [InlineData(0, 0)]
    public void PlaneOnHorizontalFace_UsesTheLimitFromBelow(double z, double expected)
    {
        var result = SliceAt(ModelFactory.Stairs(), z);
        Assert.Equal(expected, result.Region.AreaMm2, 9);
        Assert.Empty(result.JoinedGaps);
    }

    [Fact]
    public void PlaneThroughEquatorEdges_StaysClosed()
    {
        var octahedron = ModelFactory.Globe(new Vec3(5, 5, 5), 4, 2, (_, _) => 5);
        var result = SliceAt(octahedron, octahedron.Vertices[1].Z);
        Assert.Equal(50, result.Region.AreaMm2, 6);
        Assert.Empty(result.JoinedGaps);
    }

    [Fact]
    public void PlaneThroughSingleVertex_StaysClosed()
    {
        // 五角柱側放，中間高度恰有一條稜線與頂點。
        var prism = ModelFactory.Prism([(0, 0), (10, 0), (15, 5), (10, 10), (0, 10)], 0, 10);
        Assert.Equal(150, SliceAt(prism, 5).Region.AreaMm2, 9);
    }

    [Fact]
    public void ModelsSharingALayer_AreUnited()
    {
        var a = MeshRepairer.Repair(ModelFactory.Cube(10));
        var b = MeshRepairer.Repair(ModelFactory.Box(new(20, 0, 0), new(30, 10, 4)));
        var layers = LayerSchedule.Create(10, 0.2, 0.2);
        var results = Slicer.Slice([a, b], layers);
        Assert.Equal(200, results[0].Region.AreaMm2, 9);
        Assert.Equal(100, results[^1].Region.AreaMm2, 9);
    }

    [Fact]
    public void LargeHole_LeavesLayerOpenAndReported()
    {
        var sphere = ModelFactory.Sphere(10, 120, 20);
        var cut = new Mesh(sphere.Vertices, sphere.Triangles.Where(t =>
            sphere.Vertices[t.A].X < 15 || sphere.Vertices[t.B].X < 15 || sphere.Vertices[t.C].X < 15).ToArray());
        var model = MeshRepairer.Repair(cut);
        if (model.Report.FilledHoles > 0)
        {
            // 開口邊數在補面上限內時改由較細的球體驗證。
            sphere = ModelFactory.Sphere(10, 400, 100);
            model = MeshRepairer.Repair(new Mesh(sphere.Vertices, sphere.Triangles.Where(t => sphere.Vertices[t.A].X < 15).ToArray()));
        }

        Assert.True(model.Report.HasUnfixedIssues);
        var gap = Assert.Single(Slicer.SliceAt(model, 10.01).OpenGaps);
        Assert.True(gap.WidthMm > 10);
        Assert.Empty(Slicer.SliceAt(model, 0.5).OpenGaps);
    }

    [Theory]
    [InlineData(0.08, true)]
    [InlineData(0.12, false)]
    public void Crack_IsJoinedOnlyWithinTolerance(double width, bool joined)
    {
        // 高 200 段的方塊，右側中間有一條超過 100 條邊的細縫，無法自動補面。
        var model = MeshRepairer.Repair(CrackedTower(width));
        Assert.Equal(1, model.Report.Holes - model.Report.FilledHoles);
        var result = Slicer.SliceAt(model, 10.03);
        Assert.Equal(joined ? 1 : 0, result.JoinedGaps.Count);
        Assert.Equal(joined ? 0 : 1, result.OpenGaps.Count);
        Assert.Equal(width, (joined ? result.JoinedGaps : result.OpenGaps)[0].WidthMm, 6);
        Assert.Equal(joined ? 100 : 0, result.Region.AreaMm2, 6);
    }

    private static Mesh CrackedTower(double crack)
    {
        const int steps = 200;
        (double X, double Y)[] outline = [(10, 5 + crack / 2), (10, 10), (0, 10), (0, 0), (10, 0), (10, 5 - crack / 2)];
        var vertices = new List<Vec3>();
        var triangles = new List<Triangle>();
        for (int k = 0; k <= steps; k++)
        {
            vertices.AddRange(outline.Select(p => new Vec3(p.X, p.Y, k * 0.1)));
        }

        for (int k = 0; k < steps; k++)
        {
            for (int i = 0; i < 5; i++)
            {
                int a = k * 6 + i;
                triangles.Add(new(a, a + 1, a + 7));
                triangles.Add(new(a, a + 7, a + 6));
            }
        }

        foreach (var t in PolygonTriangulator.Triangulate(vertices[..6]))
        {
            triangles.Add(t.Flipped());
            triangles.Add(new(t.A + steps * 6, t.B + steps * 6, t.C + steps * 6));
        }

        return new Mesh([.. vertices], [.. triangles]);
    }

    [Fact]
    public void ShellsSharingAnEdge_StayClosed()
    {
        var mesh = ModelFactory.Combine(ModelFactory.Cube(10), ModelFactory.Box(new Vec3(10, 10, 0), new Vec3(20, 20, 10)));
        var result = SliceAt(mesh, 5);
        Assert.Equal(200, result.Region.AreaMm2, 6);
        Assert.Empty(result.JoinedGaps);
    }

    [Fact]
    public void OverlappingCavitiesWithACore_AreFlagged()
    {
        var mesh = ModelFactory.Combine(
            ModelFactory.Cube(40), ModelFactory.Box(new(5, 5, 5), new(25, 35, 35)),
            ModelFactory.Box(new(12, 6, 6), new(35, 34, 34)), ModelFactory.Box(new(15, 15, 15), new(20, 20, 20)));
        Assert.Contains(MeshRepairer.Repair(mesh).Report.Issues, i => i.Kind == IssueKind.AmbiguousNesting);
    }
}

public class SlicingPropertyTests
{
    [Fact]
    public void SectionArea_MatchesReference() => Property.Check(501, 300, random =>
    {
        var mesh = random.Next(4) == 0 ? RandomShapes.BlobWithCavity(random) : RandomShapes.Solid(random);
        double z = random.Range(0.02, 0.98) * mesh.ComputeBounds().Max.Z;
        double expected = ReferenceGeometry.SectionArea(mesh.ToSoup(), z);
        var result = Slicer.SliceAt(MeshRepairer.Repair(mesh), z);
        Assert.Empty(result.OpenGaps);
        MeshExtensions.AssertRelative(expected, result.Region.AreaMm2, 1e-6);
    });

    [Fact]
    public void PlaneThroughVertices_EqualsOneOfTheLimits() => Property.Check(601, 300, random =>
    {
        // 一半的案例保持軸對齊，讓平面同時碰到水平面、邊與頂點。
        var mesh = random.Next(2) == 0
            ? RandomShapes.OnBed(random.Next(2) == 0 ? RandomShapes.Blob(random) : RandomShapes.RandomPrism(random), random)
            : RandomShapes.Solid(random);
        var model = MeshRepairer.Repair(mesh);
        double z = model.Mesh.Vertices[random.Next(model.Mesh.Vertices.Length)].Z;
        var result = Slicer.SliceAt(model, z);
        Assert.Empty(result.OpenGaps);
        Assert.Empty(result.JoinedGaps);

        const double step = 1e-7;
        var soup = mesh.ToSoup();
        double below = ReferenceGeometry.SectionArea(soup, z - step), above = ReferenceGeometry.SectionArea(soup, z + step);
        double tolerance = 1e-4 + 1e-5 * Math.Max(below, above);
        double area = result.Region.AreaMm2;
        Assert.True(Math.Abs(area - below) <= tolerance || Math.Abs(area - above) <= tolerance,
            $"面積 {area:R} 不等於下方極限 {below:R} 或上方極限 {above:R}");
    });

    [Fact]
    public void LayerSum_StaysWithinTheoreticalBound() => Property.Check(701, 40, random =>
    {
        var mesh = RandomShapes.Solid(random);
        var model = MeshRepairer.Repair(mesh);
        double height = mesh.ComputeBounds().Max.Z, volume = ReferenceGeometry.Volume(mesh.ToSoup());
        double maxArea = Enumerable.Range(1, 199).Max(i => ReferenceGeometry.SectionArea(mesh.ToSoup(), height * i / 200));
        foreach (double h in new[] { 0.4, 0.2, 0.1 })
        {
            // 每個轉折處最多差半層；面積只增後減的形狀總變動量不超過 2 倍最大面積。
            double error = Math.Abs(LayerSum(model, h) - volume);
            double variation = 2 * maxArea * 1.05 + TotalVariation(mesh, height);
            Assert.True(error <= variation * h, $"層高 {h}：誤差 {error} 超過上限 {variation * h}");
        }
    });

    [Fact]
    public void SphereError_DecreasesWhenLayerHeightHalves()
    {
        var sphere = ModelFactory.Sphere(10, 128, 64);
        var model = MeshRepairer.Repair(sphere);
        double volume = ReferenceGeometry.Volume(sphere.ToSoup());
        double[] errors = Array.ConvertAll([0.8, 0.4, 0.2, 0.1, 0.05], h => Math.Abs(LayerSum(model, h) - volume) / volume);
        for (int i = 1; i < errors.Length; i++)
        {
            Assert.True(errors[i] < errors[i - 1], string.Join(", ", errors));
        }

        double analytic = 4.0 / 3 * Math.PI * 1000;
        Assert.True(Math.Abs(LayerSum(model, 0.05) - analytic) / analytic <= 0.005);
        Assert.True(errors[^1] <= 0.005);
    }

    private static double LayerSum(RepairedModel model, double h)
    {
        var layers = LayerSchedule.Create(model.Mesh.ComputeBounds().Max.Z, h, h);
        return Slicer.Slice([model], layers).Select((r, i) => r.Region.AreaMm2 * layers[i].Height).Sum();
    }

    private static double TotalVariation(Mesh mesh, double height)
    {
        var soup = mesh.ToSoup();
        double sum = 0, previous = 0;
        for (int i = 0; i <= 200; i++)
        {
            double area = ReferenceGeometry.SectionArea(soup, height * (i + 0.5) / 201);
            sum += Math.Abs(area - previous);
            previous = area;
        }

        return sum;
    }
}
