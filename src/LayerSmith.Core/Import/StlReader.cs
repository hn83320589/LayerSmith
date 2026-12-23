using System.Buffers.Binary;
using System.Buffers.Text;
using System.Text;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Import;

/// <summary>
/// STL 讀取器。二進位與否由檔案長度判定，不看檔頭文字，
/// 因為許多軟體輸出的二進位檔也以 solid 開頭。
/// </summary>
public static class StlReader
{
    private const int HeaderSize = 84;
    private const int FacetSize = 50;

    public static Mesh Read(byte[] data, LengthUnit unit = LengthUnit.Millimeter)
    {
        double scale = ModelImporter.ScaleOf(unit);
        if (data.Length == 0)
        {
            throw new ModelFormatException("STL 檔案是空的。");
        }

        long declared = data.Length >= HeaderSize ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(80)) : -1;
        long expected = HeaderSize + declared * FacetSize;
        if (declared >= 0 && data.Length == expected)
        {
            return ReadBinary(data, (int)declared, scale);
        }

        if (LooksLikeAscii(data))
        {
            return new AsciiParser(data, scale).Parse();
        }

        if (declared < 0)
        {
            throw new ModelFormatException(
                $"STL 檔案被截斷：二進位檔頭需要 {HeaderSize} 位元組，實際只有 {data.Length} 位元組。");
        }

        if (data.Length < expected)
        {
            long complete = (data.Length - HeaderSize) / FacetSize;
            throw new ModelFormatException(
                $"STL 檔案被截斷：檔頭宣告 {declared} 個三角形，應有 {expected} 位元組，" +
                $"實際只有 {data.Length} 位元組（完整的三角形 {complete} 個）。");
        }

        return ReadBinary(data, (int)declared, scale); // 部分軟體會在結尾附加資料，多出的部分可忽略。
    }

    private static bool LooksLikeAscii(byte[] data)
    {
        var head = data.AsSpan(0, Math.Min(data.Length, 1024));
        foreach (byte b in head)
        {
            if (b < 32 && b is not ((byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'\f'))
            {
                return false;
            }
        }

        return Encoding.ASCII.GetString(head).TrimStart('?', ' ', '\t', '\r', '\n')
            .StartsWith("solid", StringComparison.OrdinalIgnoreCase);
    }

    private static Mesh ReadBinary(byte[] data, int count, double scale)
    {
        if (count == 0)
        {
            throw new ModelFormatException("STL 檔案沒有任何三角形。");
        }

        var vertices = new Vec3[count * 3];
        for (int i = 0; i < count; i++)
        {
            var facet = data.AsSpan(HeaderSize + i * FacetSize + 12, 36);
            for (int v = 0; v < 3; v++)
            {
                var p = new Vec3(
                    BinaryPrimitives.ReadSingleLittleEndian(facet[(v * 12)..]),
                    BinaryPrimitives.ReadSingleLittleEndian(facet[(v * 12 + 4)..]),
                    BinaryPrimitives.ReadSingleLittleEndian(facet[(v * 12 + 8)..])) * scale;
                if (!p.IsWithin(ModelImporter.MaxCoordinateMm))
                {
                    throw new ModelFormatException($"第 {i + 1} 個三角形的座標無效，或超過 {ModelImporter.MaxCoordinateMm} mm。");
                }

                vertices[i * 3 + v] = p;
            }
        }

        return FromSoup(vertices);
    }

    private static Mesh FromSoup(Vec3[] vertices)
    {
        var triangles = new Triangle[vertices.Length / 3];
        for (int i = 0; i < triangles.Length; i++)
        {
            triangles[i] = new Triangle(i * 3, i * 3 + 1, i * 3 + 2);
        }

        return new Mesh(vertices, triangles);
    }

    private sealed class AsciiParser(byte[] data, double scale)
    {
        private readonly List<Vec3> _vertices = [];
        private int _position = data is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
        private int _line = 1;

        public Mesh Parse()
        {
            while (TryNextToken(out var token))
            {
                if (!Is(token, "solid"))
                {
                    throw Unexpected("solid", token);
                }

                SkipLine();
                ParseSolid();
            }

            return _vertices.Count > 0
                ? FromSoup([.. _vertices])
                : throw new ModelFormatException("STL 檔案沒有任何三角形。");
        }

        private void ParseSolid()
        {
            while (true)
            {
                var token = NextToken("facet 或 endsolid");
                if (Is(token, "endsolid"))
                {
                    SkipLine();
                    return;
                }

                if (!Is(token, "facet"))
                {
                    throw Unexpected("facet 或 endsolid", token);
                }

                Expect("normal");
                SkipToken(3);
                Expect("outer");
                Expect("loop");
                for (int i = 0; i < 3; i++)
                {
                    Expect("vertex");
                    var p = new Vec3(Number(), Number(), Number()) * scale;
                    if (!p.IsWithin(ModelImporter.MaxCoordinateMm))
                    {
                        throw new ModelFormatException($"STL 第 {_line} 行的座標超過 {ModelImporter.MaxCoordinateMm} mm。");
                    }

                    _vertices.Add(p);
                }

                Expect("endloop");
                Expect("endfacet");
            }
        }

        private void SkipToken(int count)
        {
            for (int i = 0; i < count; i++)
            {
                NextToken("法向量數值"); // 法向量由頂點順序重新計算，檔案中的值常有錯誤。
            }
        }

        private double Number()
        {
            var token = NextToken("座標數值");
            var digits = token is [(byte)'+', ..] ? token[1..] : token;
            if (!Utf8Parser.TryParse(digits, out double value, out int used) || used != digits.Length || !double.IsFinite(value))
            {
                throw Unexpected("座標數值", token);
            }

            return value;
        }

        private void Expect(string keyword)
        {
            var token = NextToken(keyword);
            if (!Is(token, keyword))
            {
                throw Unexpected(keyword, token);
            }
        }

        private ReadOnlySpan<byte> NextToken(string expected) =>
            TryNextToken(out var token)
                ? token
                : throw new ModelFormatException(
                    $"STL 檔案被截斷：在第 {_line} 行結束，還缺少 {expected}（已讀到 {_vertices.Count / 3} 個完整的三角形）。");

        private bool TryNextToken(out ReadOnlySpan<byte> token)
        {
            while (_position < data.Length && data[_position] <= ' ')
            {
                if (data[_position++] == '\n')
                {
                    _line++;
                }
            }

            int start = _position;
            while (_position < data.Length && data[_position] > ' ')
            {
                _position++;
            }

            token = data.AsSpan(start, _position - start);
            return token.Length > 0;
        }

        private void SkipLine()
        {
            while (_position < data.Length && data[_position] != '\n')
            {
                _position++;
            }
        }

        private static bool Is(ReadOnlySpan<byte> token, string keyword) =>
            Ascii.EqualsIgnoreCase(token, keyword);

        private ModelFormatException Unexpected(string expected, ReadOnlySpan<byte> actual) =>
            new($"STL 第 {_line} 行格式錯誤：應為 {expected}，實際為「{Encoding.UTF8.GetString(actual)}」。");
    }
}
