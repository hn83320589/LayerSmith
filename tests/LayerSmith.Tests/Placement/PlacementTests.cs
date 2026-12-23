using LayerSmith.Core.Geometry;
using LayerSmith.Core.Placement;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Placement;

public class ModelPlacementTests
{
    [Fact]
    public void Apply_CentersOnBedAndDropsToSurface()
    {
        var bounds = new ModelPlacement(110, 100).Apply(ModelFactory.Box(new(-5, -5, -30), new(5, 15, -10))).ComputeBounds();
        Assert.Equal(new Vec3(105, 90, 0), bounds.Min);
        Assert.Equal(new Vec3(115, 110, 20), bounds.Max);
    }

    [Fact]
    public void Scale_IsUniform()
    {
        var cube = new ModelPlacement(0, 0) { Scale = 2.5 }.Apply(ModelFactory.Cube(4));
        Assert.Equal(1000, cube.SignedVolume(), 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    [InlineData(double.NaN)]
    public void Scale_OutOfRange_IsRejected(double scale) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelPlacement(0, 0) { Scale = scale });

    [Fact]
    public void QuarterTurn_IsExact()
    {
        var turned = new ModelPlacement(10, 10).Rotate(new Vec3(1, 0, 0), 90).Apply(ModelFactory.Box(default, new(2, 4, 6)));
        Assert.Equal(new Vec3(2, 6, 4), turned.ComputeBounds().Size);
    }

    [Fact]
    public void ManyRotations_DoNotDistort()
    {
        var placement = new ModelPlacement(0, 0);
        for (int i = 0; i < 1000; i++)
        {
            placement = placement.Rotate(new Vec3(1, 2, i % 3), 7);
        }

        Assert.Equal(8000, placement.Apply(ModelFactory.Cube(20)).SignedVolume(), 6);
    }

    [Fact]
    public void LayFlat_PutsTheChosenFaceOnTheBed() => Property.Check(1501, 200, random =>
    {
        var mesh = RandomShapes.RandomPrism(random);
        var placement = new ModelPlacement(50, 50).Rotate(new Vec3(random.Range(-1, 1), random.Range(-1, 1), random.Range(-1, 1)), random.Range(0, 360));
        var placed = placement.Apply(mesh);
        int face = random.Next(mesh.Triangles.Length);
        var flat = placement.LayFlat(placed.NormalOf(face)).Apply(mesh);
        Assert.Equal(-1, flat.NormalOf(face).Z, 9);
        MeshExtensions.AssertRelative(mesh.SignedVolume(), flat.SignedVolume(), 1e-9);
        Assert.True(flat.ComputeBounds().Min.Z == 0 || Math.Abs(flat.ComputeBounds().Min.Z) < 1e-12);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void FaceDown_HandlesVerticalNormals(double z)
    {
        var turned = Rotation3.FaceDown(new Vec3(0, 0, z)).Apply(new Vec3(0, 0, z));
        Assert.Equal(-1, turned.Z, 12);
    }
}

public class PlacementCheckerTests
{
    private static readonly BuildVolume Volume = new(220, 220, 250);

    private static List<PlacementIssue> Check(params Mesh[] meshes) =>
        PlacementChecker.Check(meshes.Select((m, i) => ($"模型{i + 1}", m)).ToArray(), Volume);

    [Fact]
    public void ModelInsideVolume_HasNoIssue() => Assert.Empty(Check(ModelFactory.Cube(20)));

    [Fact]
    public void ModelExactlyFillingVolume_HasNoIssue() => Assert.Empty(Check(ModelFactory.Box(default, new(220, 220, 250))));

    [Theory]
    [InlineData(-1, 0, 0, "左側")]
    [InlineData(205, 0, 0, "右側")]
    [InlineData(0, -2, 0, "前側")]
    [InlineData(0, 201, 0, "後側")]
    [InlineData(0, 0, 240, "上方")]
    public void ModelOutside_NamesTheSide(double x, double y, double z, string side)
    {
        var issue = Assert.IsType<OutOfVolumeIssue>(Assert.Single(Check(ModelFactory.Box(new(x, y, z), new(x + 20, y + 20, z + 20)))));
        Assert.Contains(side, issue.Message);
        Assert.Contains("模型1", issue.Message);
    }

    [Theory]
    [InlineData(10, 10, true)]
    [InlineData(19.99, 0, true)]
    [InlineData(20, 0, false)] // 緊貼
    [InlineData(20, 5, false)]
    [InlineData(40, 0, false)]
    [InlineData(0, 0, true)] // 完全重合
    public void Overlap_IsDistinguishedFromTouching(double x, double y, bool expected)
    {
        var issues = Check(ModelFactory.Cube(20), ModelFactory.Box(new(x, y, 0), new(x + 20, y + 20, 20)));
        Assert.Equal(expected, issues.OfType<OverlapIssue>().Any());
    }

    [Fact]
    public void ModelSwallowedByAnother_Overlaps() =>
        Assert.Single(Check(ModelFactory.Cube(40), ModelFactory.Box(new(10, 10, 10), new(20, 20, 20))).OfType<OverlapIssue>());

    [Fact]
    public void IntersectingBoundsWithoutContact_DoNotOverlap()
    {
        // 小方塊位於 T 形懸臂下方的空間。
        var issues = Check(ModelFactory.TCantilever(), ModelFactory.Box(new(1, 1, 0), new(10, 10, 15)));
        Assert.Empty(issues);
    }

    [Fact]
    public void ModelInsideACavity_DoesNotOverlap() =>
        Assert.Empty(Check(ModelFactory.HollowCube(), ModelFactory.Box(new(8, 8, 8), new(12, 12, 12))));
}
