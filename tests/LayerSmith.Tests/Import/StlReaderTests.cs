using System.Buffers.Binary;
using System.Text;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Import;

public class StlReaderTests
{
    private static readonly Mesh Cube = ModelFactory.Cube(20);

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    [Fact]
    public void Binary_ReadsAllTriangles()
    {
        var mesh = StlReader.Read(StlWriter.ToBinary(Cube));
        Assert.Equal(12, mesh.Triangles.Length);
        Assert.Equal(8000, mesh.SignedVolume(), 9);
    }

    [Theory]
    [InlineData("solid exported by CAD")]
    [InlineData("solid")]
    [InlineData("SOLID facet normal 0 0 1")]
    public void Binary_WithSolidHeader_IsStillBinary(string header)
    {
        var mesh = StlReader.Read(StlWriter.ToBinary(Cube, header));
        Assert.Equal(12, mesh.Triangles.Length);
    }

    [Fact]
    public void Binary_WithSolidHeaderPaddedBySpaces_IsStillBinary()
    {
        var mesh = StlReader.Read(StlWriter.ToBinary(Cube, "solid cube".PadRight(80)));
        Assert.Equal(12, mesh.Triangles.Length);
    }

    [Fact]
    public void Ascii_MatchesBinary()
    {
        var mesh = StlReader.Read(Ascii(StlWriter.ToAscii(Cube)));
        Assert.Equal(StlReader.Read(StlWriter.ToBinary(Cube)).Vertices, mesh.Vertices);
    }

    [Theory]
    [InlineData("solid name with facet words\n", "\n")]
    [InlineData("solid\n", "\r\n")]
    [InlineData("  SOLID Upper\n", "\n")]
    public void Ascii_ToleratesHeaderAndLineEndings(string header, string newline)
    {
        string body = StlWriter.ToAscii(Cube);
        string text = (header + body[(body.IndexOf('\n') + 1)..]).Replace("\n", newline);
        Assert.Equal(12, StlReader.Read(Ascii(text)).Triangles.Length);
    }

    [Fact]
    public void Ascii_WithByteOrderMark_IsRead()
    {
        byte[] data = [0xEF, 0xBB, 0xBF, .. Ascii(StlWriter.ToAscii(Cube))];
        Assert.Equal(12, StlReader.Read(data).Triangles.Length);
    }

    [Fact]
    public void Ascii_MultipleSolids_AreCombined()
    {
        string text = StlWriter.ToAscii(Cube, "a") + StlWriter.ToAscii(Cube, "b");
        Assert.Equal(24, StlReader.Read(Ascii(text)).Triangles.Length);
    }

    [Theory]
    [InlineData("1e1", 10)]
    [InlineData("+2.5E+0", 2.5)]
    [InlineData("-.5", -0.5)]
    public void Ascii_ParsesNumberForms(string text, double expected)
    {
        string stl = $"solid\nfacet normal 0 0 1\nouter loop\nvertex {text} 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid\n";
        Assert.Equal(expected, StlReader.Read(Ascii(stl)).Vertices[0].X);
    }

    [Fact]
    public void Ascii_IsIndependentOfCulture()
    {
        using var _ = new CultureScope("de-DE");
        Assert.Equal(8000, StlReader.Read(Ascii(StlWriter.ToAscii(Cube))).SignedVolume(), 9);
    }

    [Theory]
    [InlineData("binary header")]
    [InlineData("solid binary header")]
    public void TruncatedBinary_ReportsDeclaredAndActualSize(string header)
    {
        byte[] data = StlWriter.ToBinary(Cube, header)[..^70];
        var error = Assert.Throws<ModelFormatException>(() => StlReader.Read(data));
        Assert.Contains("截斷", error.Message);
        Assert.Contains("宣告 12 個三角形", error.Message);
        Assert.Contains("684 位元組", error.Message);
        Assert.Contains("614 位元組", error.Message);
        Assert.Contains("完整的三角形 10 個", error.Message);
    }

    [Fact]
    public void TruncatedHeader_IsReported()
    {
        var error = Assert.Throws<ModelFormatException>(() => StlReader.Read(new byte[40]));
        Assert.Contains("截斷", error.Message);
    }

    [Theory]
    [InlineData("vertex", "vertex")]
    [InlineData("endloop", "endloop")]
    [InlineData("endfacet", "endfacet")]
    [InlineData("endsolid", "endsolid")]
    public void TruncatedAscii_ReportsLineAndMissingElement(string cutBefore, string missing)
    {
        string text = StlWriter.ToAscii(Cube);
        var error = Assert.Throws<ModelFormatException>(() => StlReader.Read(Ascii(text[..text.LastIndexOf(cutBefore, StringComparison.Ordinal)])));
        Assert.Contains("截斷", error.Message);
        Assert.Contains(missing, error.Message);
        Assert.Matches(@"第 \d+ 行", error.Message);
    }

    [Fact]
    public void Ascii_WithInvalidNumber_ReportsLine()
    {
        var error = Assert.Throws<ModelFormatException>(() =>
            StlReader.Read(Ascii("solid\nfacet normal 0 0 1\nouter loop\nvertex 1,5 0 0\n")));
        Assert.Contains("第 4 行", error.Message);
        Assert.Contains("1,5", error.Message);
    }

    [Fact]
    public void EmptyFile_IsRejected() => Assert.Throws<ModelFormatException>(() => StlReader.Read([]));

    [Fact]
    public void FilesWithoutTriangles_AreRejected()
    {
        Assert.Throws<ModelFormatException>(() => StlReader.Read(new byte[84]));
        Assert.Throws<ModelFormatException>(() => StlReader.Read(Ascii("solid empty\nendsolid empty\n")));
    }

    [Fact]
    public void Binary_WithNaN_IsRejected()
    {
        byte[] data = StlWriter.ToBinary(Cube);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(84 + 50 * 3 + 12), float.NaN);
        var error = Assert.Throws<ModelFormatException>(() => StlReader.Read(data));
        Assert.Contains("第 4 個三角形", error.Message);
    }

    [Fact]
    public void AbsurdlyLargeCoordinates_AreRejected()
    {
        byte[] data = StlWriter.ToBinary(Cube);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(84 + 12), 1e30f);
        Assert.Contains("100000 mm", Assert.Throws<ModelFormatException>(() => StlReader.Read(data)).Message);
        string ascii = StlWriter.ToAscii(Cube).Replace("vertex 20", "vertex 1e30");
        Assert.Contains("100000 mm", Assert.Throws<ModelFormatException>(() => StlReader.Read(Ascii(ascii))).Message);
        Assert.Throws<ModelFormatException>(() => ObjReader.Read(Ascii("v 1e30 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n")));
    }

    [Fact]
    public void Binary_WithTrailingBytes_IsAccepted()
    {
        byte[] data = [.. StlWriter.ToBinary(Cube), 1, 2, 3];
        Assert.Equal(12, StlReader.Read(data).Triangles.Length);
    }

    [Fact]
    public void Inches_AreConverted()
    {
        var mesh = StlReader.Read(StlWriter.ToBinary(ModelFactory.Cube(2)), LengthUnit.Inch);
        Assert.Equal(50.8, mesh.ComputeBounds().Max.X, 12);
    }
}
