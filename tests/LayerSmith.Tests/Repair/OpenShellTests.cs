using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Slicing;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Repair;

/// <summary>面沒有相連，或破洞太大而沒有補的模型。</summary>
public class OpenShellTests
{
    private const double Seam = 0.01;

    private static readonly Mesh Neighbour = ModelFactory.Box(new(40, 0, 0), new(60, 20, 20));

    [Fact]
    public void SixUnstitchedFaces_AreJoinedLayerByLayer()
    {
        // 六個面各往外移 0.01 mm：每個面自成一片，邊界只有 4 條邊。
        var model = MeshRepairer.Repair(ModelFactory.Combine(Pieces(ModelFactory.Cube(20), Seam, [0, 1], [2, 3], [4, 5], [6, 7], [8, 9], [10, 11]), Neighbour));
        AssertJoined(model, 800);
        Assert.Equal(2, model.Report.Shells);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void OneUnstitchedFace_IsJoinedToTheRest(int face)
    {
        int[] panel = [face * 2, face * 2 + 1];
        var model = MeshRepairer.Repair(ModelFactory.Combine(
            Pieces(ModelFactory.Cube(20), Seam, panel, [.. Enumerable.Range(0, 12).Except(panel)]), Neighbour));
        var slice = Slicer.SliceAt(model, 10);
        Assert.Empty(slice.OpenGaps);
        Assert.Equal(800, slice.Region.AreaMm2, 0);
        Assert.True(model.Report.HasUnfixedIssues);
    }

    [Fact]
    public void TwoUnstitchedHalves_AreJoined()
    {
        // 每半是三個相鄰的面。各自補面會得到兩個缺了中間的實體。
        var cube = ModelFactory.Cube(20);
        int[] half = [.. Enumerable.Range(0, 12).Where(i => TouchesPlane(cube, cube.Triangles[i], 0))];
        Assert.Equal(6, half.Length);
        var model = MeshRepairer.Repair(ModelFactory.Combine(
            Pieces(cube, Seam, half, [.. Enumerable.Range(0, 12).Except(half)]), Neighbour));
        AssertJoined(model, 800);
    }

    [Fact]
    public void UnstitchedInsideOutModel_IsTurnedAsAWhole()
    {
        var cube = ModelFactory.Cube(20);
        var insideOut = new Mesh(cube.Vertices, Array.ConvertAll(cube.Triangles, t => t.Flipped()));
        var model = MeshRepairer.Repair(Pieces(insideOut, -Seam, [0, 1], [2, 3], [4, 5], [6, 7], [8, 9], [10, 11]));
        AssertJoined(model, 400);
    }

    [Fact]
    public void LooseSheet_IsReportedInsteadOfVanishing()
    {
        // 旁邊沒有東西可以接的一片面：補成雙層只會讓它無聲消失。
        var sheet = new Mesh([new(0, 0, 0), new(20, 0, 0), new(20, 0, 20), new(0, 0, 20)], [new(0, 1, 2), new(0, 2, 3)]);
        var model = MeshRepairer.Repair(ModelFactory.Combine(sheet, Neighbour));
        Assert.Equal(0, model.Report.FilledHoles);
        Assert.True(model.Report.HasUnfixedIssues);
        Assert.Single(Slicer.SliceAt(model, 10).OpenGaps);
    }

    [Theory]
    [InlineData(5, 20, false)] // 上寬下窄
    [InlineData(5, 20, true)]
    [InlineData(20, 5, false)]
    [InlineData(20, 5, true)]
    public void OpenTop_WithTooManyEdges_KeepsItsCrossSection(double bottom, double top, bool flipped)
    {
        var model = MeshRepairer.Repair(Lathe(flipped, new(50, 60, 5), (bottom, 0), (top, 20)));
        Assert.Contains(model.Report.Issues, i => i is { Kind: IssueKind.Hole, Status: IssueStatus.NotFixed });
        AssertSection(model, 15, (bottom + top) / 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenFunnelWithSpout_KeepsItsCrossSection(bool flipped)
    {
        var model = MeshRepairer.Repair(Lathe(flipped, new(0, 0, 0), (3, 0), (3, 15), (25, 20)));
        AssertSection(model, 7, 3);
        AssertSection(model, 17.5, 14);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenFlare_KeepsItsCrossSection(bool flipped)
    {
        var model = MeshRepairer.Repair(Lathe(flipped, new(0, 0, 0), (4, 0), (5, 10), (9, 16), (25, 20)));
        AssertSection(model, 5, 4.5);
        AssertSection(model, 13, 7);
        AssertSection(model, 18, 17);
    }

    [Fact]
    public void SplitModels_AreEitherJoinedCorrectlyOrBlocked()
    {
        int joined = 0, total = 0;
        Property.Check(404, 150, random =>
        {
            // 沿任意平面把模型的面分成兩群，其中一群錯開 0.02 mm，再隨機整體翻面。
            var solid = RandomShapes.Solid(random);
            if (random.Next(2) == 0)
            {
                solid = ModelFactory.Inverted(solid);
            }

            Vec3 Direction() => new Vec3(random.Range(-1, 1), random.Range(-1, 1), random.Range(-1, 1)).Normalized();
            var normal = Direction();
            double middle = Vec3.Dot(solid.ComputeBounds().Center, normal);
            var sides = solid.Triangles.ToLookup(t =>
                Vec3.Dot(solid.Vertices[t.A] + solid.Vertices[t.B] + solid.Vertices[t.C], normal) / 3 > middle);
            var shift = Direction() * 0.02;
            var split = ModelFactory.Combine(
                new Mesh(solid.Vertices, [.. sides[false]]), new Mesh(Array.ConvertAll(solid.Vertices, v => v + shift), [.. sides[true]]));
            var model = MeshRepairer.Repair(split);
            var whole = MeshRepairer.Repair(solid);
            var bounds = solid.ComputeBounds();
            for (int i = 1; i < 8; i++)
            {
                double z = bounds.Min.Z + bounds.Size.Z * (i + random.Range(-0.3, 0.3)) / 8;
                var actual = Slicer.SliceAt(model, z);
                total++;
                if (actual.OpenGaps.Count > 0)
                {
                    continue; // 該層列為錯誤，禁止輸出。
                }

                joined++;
                double below = Slicer.SliceAt(whole, z - 0.03).Region.AreaMm2, at = Slicer.SliceAt(whole, z).Region.AreaMm2, above = Slicer.SliceAt(whole, z + 0.03).Region.AreaMm2;
                double tolerance = 0.03 * PerimeterMm(Slicer.SliceAt(whole, z).Region) + 2 * Math.Max(Math.Abs(above - at), Math.Abs(at - below)) + 0.01;
                Assert.True(Math.Abs(actual.Region.AreaMm2 - at) <= tolerance, $"z={z}：應為 {at} ± {tolerance}，實際 {actual.Region.AreaMm2}");
            }
        });
        Assert.True(joined > total * 0.8, $"只有 {joined}/{total} 層成功接合");
    }

    private static double PerimeterMm(Region region) => region.Rings.Sum(r => PlaneGeometry.LengthMm(r, true));

    private static void AssertJoined(RepairedModel model, double area)
    {
        Assert.Equal(0, model.Report.FilledHoles);
        Assert.True(model.Report.HasUnfixedIssues);
        foreach (double z in new[] { 0.5, 10, 19.5 })
        {
            var slice = Slicer.SliceAt(model, z);
            Assert.Empty(slice.OpenGaps);
            Assert.NotEmpty(slice.JoinedGaps);
            Assert.InRange(slice.Region.AreaMm2, area - 1, area + 1);
        }
    }

    private static void AssertSection(RepairedModel model, double z, double radius)
    {
        var slice = Slicer.SliceAt(model, z);
        Assert.Empty(slice.OpenGaps);
        double expected = Sides / 2.0 * radius * radius * Math.Sin(2 * Math.PI / Sides);
        Assert.Equal(expected, slice.Region.AreaMm2, 3);
    }

    private const int Sides = 120;

    /// <summary>有底、沒有頂蓋的旋轉體；開口有 120 條邊，超過自動補面的上限。</summary>
    private static Mesh Lathe(bool flipped, Vec3 at, params (double Radius, double Z)[] profile)
    {
        var vertices = new List<Vec3>();
        var triangles = new List<Triangle>();
        foreach (var (radius, z) in profile)
        {
            vertices.AddRange(Enumerable.Range(0, Sides).Select(i =>
                at + new Vec3(radius * Math.Cos(2 * Math.PI * i / Sides), radius * Math.Sin(2 * Math.PI * i / Sides), z)));
        }

        for (int i = 0; i < Sides; i++)
        {
            int j = (i + 1) % Sides;
            for (int k = 0; k + 1 < profile.Length; k++)
            {
                int low = k * Sides, high = low + Sides;
                triangles.Add(new(low + i, low + j, high + j));
                triangles.Add(new(low + i, high + j, high + i));
            }

            if (i > 1)
            {
                triangles.Add(new(0, i, i - 1));
            }
        }

        return new Mesh([.. vertices], [.. triangles.Select(t => flipped ? t.Flipped() : t)]);
    }

    /// <summary>把模型拆成互不共用頂點的幾片，每片沿自己的平均法向量往外移。</summary>
    private static Mesh Pieces(Mesh mesh, double offset, params int[][] pieces) => ModelFactory.Combine([.. pieces.Select(piece =>
    {
        var normal = new Vec3(0, 0, 0);
        foreach (int i in piece)
        {
            var t = mesh.Triangles[i];
            normal += Vec3.Cross(mesh.Vertices[t.B] - mesh.Vertices[t.A], mesh.Vertices[t.C] - mesh.Vertices[t.A]);
        }

        var shift = normal * (offset / normal.Length);
        return new Mesh(Array.ConvertAll(mesh.Vertices, v => v + shift), [.. piece.Select(i => mesh.Triangles[i])]);
    })]);

    private static bool TouchesPlane(Mesh mesh, Triangle t, double value)
    {
        Vec3 a = mesh.Vertices[t.A], b = mesh.Vertices[t.B], c = mesh.Vertices[t.C];
        return (a.X == value && b.X == value && c.X == value)
            || (a.Y == value && b.Y == value && c.Y == value)
            || (a.Z == value && b.Z == value && c.Z == value);
    }
}
