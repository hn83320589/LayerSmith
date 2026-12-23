using System.Text;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Import;

public class ObjReaderTests
{
    private const string Tetrahedron = "v 0 0 0\nv 10 0 0\nv 0 10 0\nv 0 0 10\n";
    private const double TetrahedronVolume = 1000.0 / 6;

    private static Mesh Read(string text, LengthUnit unit = LengthUnit.Millimeter) =>
        ObjReader.Read(Encoding.UTF8.GetBytes(text), unit);

    [Theory]
    [InlineData("f 1 3 2\nf 1 2 4\nf 2 3 4\nf 3 1 4\n")]
    [InlineData("f 1/1 3/1 2/1\nf 1/1 2/1 4/1\nf 2/1 3/1 4/1\nf 3/1 1/1 4/1\n")]
    [InlineData("f 1//1 3//1 2//1\nf 1//1 2//1 4//1\nf 2//1 3//1 4//1\nf 3//1 1//1 4//1\n")]
    [InlineData("f 1/1/1 3/1/1 2/1/1\nf 1/1/1 2/1/1 4/1/1\nf 2/1/1 3/1/1 4/1/1\nf 3/1/1 1/1/1 4/1/1\n")]
    [InlineData("f -4 -2 -3\nf -4 -3 -1\nf -3 -2 -1\nf -2 -4 -1\n")]
    [InlineData("f -4/-1/-1 -2/-1/-1 -3/-1/-1\nf 1 2//5 -1\nf 2 3 4\nf 3 1 4\n")]
    public void FaceNotations_AreEquivalent(string faces)
    {
        var mesh = Read(Tetrahedron + "vt 0 0\nvn 0 0 1\n" + faces);
        Assert.Equal(4, mesh.Triangles.Length);
        Assert.Equal(TetrahedronVolume, mesh.SignedVolume(), 9);
    }

    [Fact]
    public void NegativeIndices_AreRelativeToVerticesReadSoFar()
    {
        var mesh = Read("v 0 0 0\nv 1 0 0\nv 0 1 0\nf -3 -2 -1\nv 5 5 5\nv 6 5 5\nv 5 6 5\nf -3 -2 -1\n");
        Assert.Equal(new Triangle(0, 1, 2), mesh.Triangles[0]);
        Assert.Equal(new Triangle(3, 4, 5), mesh.Triangles[1]);
    }

    [Fact]
    public void QuadFaces_FormClosedCube()
    {
        var mesh = Read(
            "v 0 0 0\nv 2 0 0\nv 2 2 0\nv 0 2 0\nv 0 0 2\nv 2 0 2\nv 2 2 2\nv 0 2 2\n" +
            "f 4 3 2 1\nf 5 6 7 8\nf 1 2 6 5\nf 2 3 7 6\nf 3 4 8 7\nf 4 1 5 8\n");
        Assert.Equal(12, mesh.Triangles.Length);
        Assert.Equal(8, mesh.SignedVolume(), 12);
    }

    [Fact]
    public void ConcavePolygonFaces_KeepExactVolume()
    {
        // L 形柱體：底面積 3，高 1。
        var mesh = Read(
            "v 0 0 0\nv 2 0 0\nv 2 1 0\nv 1 1 0\nv 1 2 0\nv 0 2 0\n" +
            "v 0 0 1\nv 2 0 1\nv 2 1 1\nv 1 1 1\nv 1 2 1\nv 0 2 1\n" +
            "f 6 5 4 3 2 1\nf 7 8 9 10 11 12\n" +
            "f 1 2 8 7\nf 2 3 9 8\nf 3 4 10 9\nf 4 5 11 10\nf 5 6 12 11\nf 6 1 7 12\n");
        Assert.Equal(3, mesh.SignedVolume(), 12);
        Assert.Equal(20, mesh.Triangles.Length);
    }

    [Fact]
    public void LineContinuationCommentsAndUnknownKeywords_AreHandled()
    {
        var mesh = Read("mtllib x.mtl\no thing\n" + Tetrahedron + "g a\ns off\nf 1 \\\n 3 \\\n 2 # 底面\nusemtl m\n");
        Assert.Equal(new Triangle(0, 2, 1), Assert.Single(mesh.Triangles));
    }

    [Fact]
    public void VertexWithColorOrWeight_IgnoresExtraValues()
    {
        var mesh = Read("v 0 0 0 1 0 0\nv 1 0 0 1.0\nv 0 1 0\nf 1 2 3\n");
        Assert.Equal(new Vec3(1, 0, 0), mesh.Vertices[1]);
    }

    [Theory]
    [InlineData("v 0 0 0\nv 1 0\n", "第 2 行")]
    [InlineData("v 0 0 0\nv 1 x 0\n", "第 2 行")]
    [InlineData("v 0 0 0\nv 1 0 0\nf 1 2\n", "第 3 行")]
    [InlineData(Tetrahedron + "f 1 2 9\n", "第 5 行")]
    [InlineData(Tetrahedron + "f 0 1 2\n", "第 5 行")]
    [InlineData(Tetrahedron + "f -5 1 2\n", "第 5 行")]
    [InlineData(Tetrahedron + "f 1/ 2/ 3/\n", "第 5 行")]
    [InlineData(Tetrahedron + "f 1/1/1/1 2 3\n", "第 5 行")]
    [InlineData(Tetrahedron + "f a b c\n", "第 5 行")]
    [InlineData(Tetrahedron + "f 1 2 \\", "截斷")]
    [InlineData(Tetrahedron, "沒有任何面")]
    public void InvalidContent_ReportsReason(string text, string expected)
    {
        var error = Assert.Throws<ModelFormatException>(() => Read(text));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void Inches_AreConverted()
    {
        var mesh = Read(Tetrahedron + "f 1 3 2\n", LengthUnit.Inch);
        Assert.Equal(254, mesh.Vertices[1].X, 10);
    }

    [Fact]
    public void Importer_ChoosesReaderByExtension()
    {
        string folder = Directory.CreateTempSubdirectory("layersmith-").FullName;
        try
        {
            var cube = ModelFactory.Cube(1);
            string obj = Path.Combine(folder, "a.OBJ"), stl = Path.Combine(folder, "a.stl");
            File.WriteAllText(obj, StlWriter.ToObj(cube));
            File.WriteAllBytes(stl, StlWriter.ToBinary(cube));
            Assert.Equal(16387.064, ModelImporter.Load(obj, LengthUnit.Inch).SignedVolume(), 6);
            Assert.Equal(1, ModelImporter.Load(stl).SignedVolume(), 9);
            Assert.Throws<ModelFormatException>(() => ModelImporter.Load(Path.Combine(folder, "a.3mf")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Obj_IsIndependentOfCulture()
    {
        using var _ = new CultureScope("de-DE");
        Assert.Equal(1.5, Read("v 1.5 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n").Vertices[0].X);
    }
}
