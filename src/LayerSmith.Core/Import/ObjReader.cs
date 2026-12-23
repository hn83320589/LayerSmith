using System.Globalization;
using System.Text;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Import;

/// <summary>OBJ 讀取器。只取頂點與面；材質、貼圖與法向量不影響列印。</summary>
public static class ObjReader
{
    private static readonly char[] Whitespace = [' ', '\t', '\r', '\f'];

    public static Mesh Read(byte[] data, LengthUnit unit = LengthUnit.Millimeter)
    {
        double scale = ModelImporter.ScaleOf(unit);
        var vertices = new List<Vec3>();
        var triangles = new List<Triangle>();
        var face = new List<int>();

        using var reader = new StreamReader(new MemoryStream(data), Encoding.UTF8);
        int lineNumber = 0;
        while (ReadLogicalLine(reader, ref lineNumber) is { } line)
        {
            var tokens = line.AsSpan();
            int comment = tokens.IndexOf('#');
            if (comment >= 0)
            {
                tokens = tokens[..comment];
            }

            var keyword = NextToken(ref tokens);
            if (keyword.SequenceEqual("v"))
            {
                double x = ParseCoordinate(ref tokens, lineNumber);
                double y = ParseCoordinate(ref tokens, lineNumber);
                double z = ParseCoordinate(ref tokens, lineNumber);
                var p = new Vec3(x, y, z) * scale;
                if (!p.IsWithin(ModelImporter.MaxCoordinateMm))
                {
                    throw new ModelFormatException($"OBJ 第 {lineNumber} 行的座標超過 {ModelImporter.MaxCoordinateMm} mm。");
                }

                vertices.Add(p);
            }
            else if (keyword.SequenceEqual("f"))
            {
                ParseFace(tokens, vertices, face, lineNumber);
                AddFace(face, vertices, triangles);
            }
        }

        return triangles.Count > 0
            ? new Mesh([.. vertices], [.. triangles])
            : throw new ModelFormatException("OBJ 檔案沒有任何面。");
    }

    /// <summary>讀取一行；行尾為反斜線時與下一行相接。</summary>
    private static string? ReadLogicalLine(StreamReader reader, ref int lineNumber)
    {
        string? line = reader.ReadLine();
        lineNumber++;
        while (line is not null && line.EndsWith('\\'))
        {
            string? next = reader.ReadLine();
            lineNumber++;
            if (next is null)
            {
                throw new ModelFormatException($"OBJ 檔案被截斷：第 {lineNumber - 1} 行以「\\」接續，但檔案已結束。");
            }

            line = string.Concat(line.AsSpan(0, line.Length - 1), " ", next);
        }

        return line;
    }

    private static ReadOnlySpan<char> NextToken(ref ReadOnlySpan<char> rest)
    {
        rest = rest.TrimStart(Whitespace);
        int end = rest.IndexOfAny(Whitespace);
        var token = end < 0 ? rest : rest[..end];
        rest = end < 0 ? default : rest[end..];
        return token;
    }

    private static double ParseCoordinate(ref ReadOnlySpan<char> rest, int lineNumber)
    {
        var token = NextToken(ref rest);
        if (token.IsEmpty)
        {
            throw new ModelFormatException($"OBJ 第 {lineNumber} 行的頂點不足三個座標，檔案可能被截斷。");
        }

        if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
        {
            throw new ModelFormatException($"OBJ 第 {lineNumber} 行的座標「{token}」不是有效數字。");
        }

        return value;
    }

    private static void ParseFace(ReadOnlySpan<char> rest, List<Vec3> vertices, List<int> face, int lineNumber)
    {
        face.Clear();
        while (true)
        {
            var token = NextToken(ref rest);
            if (token.IsEmpty)
            {
                break;
            }

            face.Add(ParseVertexReference(token, vertices.Count, lineNumber));
        }

        if (face.Count < 3)
        {
            throw new ModelFormatException($"OBJ 第 {lineNumber} 行的面只有 {face.Count} 個頂點，至少需要 3 個。");
        }
    }

    /// <summary>解析 v、v/vt、v//vn、v/vt/vn；負數表示由目前最後一個頂點往回數。</summary>
    private static int ParseVertexReference(ReadOnlySpan<char> token, int vertexCount, int lineNumber)
    {
        int slash = token.IndexOf('/');
        var vertexPart = slash < 0 ? token : token[..slash];
        bool valid = int.TryParse(vertexPart, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int index);
        var rest = slash < 0 ? default : token[(slash + 1)..];
        int parts = 1;
        while (valid && slash >= 0)
        {
            int next = rest.IndexOf('/');
            var part = next < 0 ? rest : rest[..next];
            bool mayBeEmpty = parts == 1 && next >= 0; // 只有 v//vn 的中間可以留空。
            valid = ++parts <= 3 && (part.IsEmpty ? mayBeEmpty : int.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _));
            slash = next;
            rest = next < 0 ? default : rest[(next + 1)..];
        }

        if (!valid)
        {
            throw new ModelFormatException($"OBJ 第 {lineNumber} 行的面索引「{token}」格式錯誤。");
        }

        int resolved = index < 0 ? vertexCount + index : index - 1;
        if (resolved < 0 || resolved >= vertexCount)
        {
            throw new ModelFormatException(
                $"OBJ 第 {lineNumber} 行引用了不存在的頂點 {index}（目前共有 {vertexCount} 個頂點）。");
        }

        return resolved;
    }

    private static void AddFace(List<int> face, List<Vec3> vertices, List<Triangle> triangles)
    {
        if (face.Count == 3)
        {
            triangles.Add(new Triangle(face[0], face[1], face[2]));
            return;
        }

        foreach (var t in PolygonTriangulator.Triangulate(face.ConvertAll(i => vertices[i])))
        {
            triangles.Add(new Triangle(face[t.A], face[t.B], face[t.C]));
        }
    }
}
