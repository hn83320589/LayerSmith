using LayerSmith.Core.Geometry;
using LayerSmith.Reference;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Foundation;

public class ArchitectureTests
{
    [Theory]
    [InlineData(typeof(Mesh))]
    [InlineData(typeof(LayerSmith.Presenters.IUiDispatcher))]
    public void NonUiAssemblies_DoNotReferenceUiLibraries(Type marker)
    {
        string[] forbidden = ["System.Windows.Forms", "System.Drawing", "OpenTK", "PresentationCore", "PresentationFramework"];
        var references = marker.Assembly.GetReferencedAssemblies().Select(a => a.Name!);
        Assert.DoesNotContain(references, name => forbidden.Any(f => name.StartsWith(f, StringComparison.Ordinal)));
    }

    [Fact]
    public void ReferenceImplementation_DependsOnNothingButTheRuntime()
    {
        var references = typeof(ReferenceGeometry).Assembly.GetReferencedAssemblies().Select(a => a.Name!);
        Assert.All(references, name => Assert.StartsWith("System", name));
    }
}

public class PropertyHarnessTests
{
    [Fact]
    public void Failure_ReportsSeedThatReproducesTheCase()
    {
        var seen = new List<int>();
        var failure = Assert.Throws<PropertyFailedException>(() => Property.Check(7, 50, random =>
        {
            int value = random.Next(100);
            seen.Add(value);
            Assert.True(value < 90);
        }));
        int seed = Property.CaseSeed(7, seen.Count - 1);
        Assert.Contains($"{Property.SeedVariable}={seed}", failure.Message);
        Assert.Equal(seen[^1], new Random(seed).Next(100));
    }

    [Fact]
    public void Check_RunsEveryCaseWithDistinctSeeds()
    {
        Assert.Equal(1000, Enumerable.Range(0, 1000).Select(i => Property.CaseSeed(1, i)).Distinct().Count());
    }
}

public class ReferenceGeometryTests
{
    [Fact]
    public void Cube_HasExactVolumeAndArea()
    {
        var soup = ModelFactory.Cube(20).ToSoup();
        Assert.Equal(8000, ReferenceGeometry.Volume(soup), 9);
        Assert.Equal(400, ReferenceGeometry.SectionArea(soup, 7.3), 9);
        Assert.Equal(0, ReferenceGeometry.SectionArea(soup, 20.5), 9);
    }

    [Fact]
    public void HollowCube_SubtractsCavity()
    {
        var soup = ModelFactory.HollowCube().ToSoup();
        Assert.Equal(7000, ReferenceGeometry.Volume(soup), 9);
        Assert.Equal(300, ReferenceGeometry.SectionArea(soup, 10), 9);
        Assert.Equal(400, ReferenceGeometry.SectionArea(soup, 2), 9);
    }

    [Fact]
    public void Sphere_ConvergesToAnalyticVolume()
    {
        double volume = ReferenceGeometry.Volume(ModelFactory.Sphere(10, 400, 200).ToSoup());
        MeshExtensions.AssertRelative(4.0 / 3 * Math.PI * 1000, volume, 3e-4);
    }

    [Theory]
    [InlineData("stairs", 40 * 20 * 5 + 30 * 20 * 5 + 20 * 20 * 5 + 10 * 20 * 5)]
    [InlineData("t", 10 * 20 * 15 + 40 * 5 * 15)]
    [InlineData("overhang45", 15 * 15 * 20 + 15 * 15 / 2.0 * 20)]
    public void Prisms_AreClosedAndOutwardFacing(string name, double expected)
    {
        var mesh = name switch
        {
            "stairs" => ModelFactory.Stairs(),
            "t" => ModelFactory.TCantilever(),
            _ => ModelFactory.Overhang(45),
        };
        Assert.Equal(expected, ReferenceGeometry.Volume(mesh.ToSoup()), 6);
        Assert.Equal(expected, mesh.SignedVolume(), 6);
    }

    [Fact]
    public void LargeModel_HasHalfAMillionTriangles()
    {
        var mesh = ModelFactory.Large();
        Assert.Equal(500_000, mesh.Triangles.Length);
        Assert.Equal(100.1, mesh.ComputeBounds().Max.Z, 9);
        Assert.True(mesh.SignedVolume() > 0);
    }
}

public class PolygonTriangulatorTests
{
    [Fact]
    public void ConcavePolygon_KeepsAreaWithoutOverlap()
    {
        Vec3[] polygon = [new(0, 0, 1), new(4, 0, 1), new(4, 4, 1), new(2, 1, 1), new(0, 4, 1)];
        var triangles = PolygonTriangulator.Triangulate(polygon);
        Assert.Equal(3, triangles.Count);
        double area = 0;
        foreach (var t in triangles)
        {
            double signed = Vec3.Cross(polygon[t.B] - polygon[t.A], polygon[t.C] - polygon[t.A]).Z / 2;
            Assert.True(signed > 0);
            area += signed;
        }

        Assert.Equal(10, area, 12);
    }

    [Fact]
    public void RandomStarPolygonsInSpace_PreserveVectorArea() => Property.Check(101, 200, random =>
    {
        int n = random.Next(4, 20);
        var u = new Vec3(random.NextDouble() - .5, random.NextDouble() - .5, random.NextDouble() - .5).Normalized();
        var v = Vec3.Cross(u, new Vec3(.3, .5, .7)).Normalized();
        var polygon = Enumerable.Range(0, n).Select(i =>
        {
            double angle = 2 * Math.PI * i / n, r = 1 + 9 * random.NextDouble();
            return u * (r * Math.Cos(angle)) + v * (r * Math.Sin(angle));
        }).ToArray();
        var normal = Vec3.Cross(u, v);
        double expected = 0, actual = 0;
        for (int i = 0; i < n; i++)
        {
            expected += Vec3.Dot(normal, Vec3.Cross(polygon[i], polygon[(i + 1) % n])) / 2;
        }

        foreach (var t in PolygonTriangulator.Triangulate(polygon))
        {
            double signed = Vec3.Dot(normal, Vec3.Cross(polygon[t.B] - polygon[t.A], polygon[t.C] - polygon[t.A])) / 2;
            Assert.True(signed > -1e-9, "三角形方向與多邊形相反");
            actual += signed;
        }

        Assert.Equal(expected, actual, 9);
    });
}
