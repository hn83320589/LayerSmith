using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Samples;

/// <summary>輸出範例模型用的 STL、OBJ 寫入器。</summary>
public static class StlWriter
{
    public static byte[] ToBinary(Mesh mesh, string header = "LayerSmith sample")
    {
        var data = new byte[84 + 50 * mesh.Triangles.Length];
        Encoding.ASCII.GetBytes(header.AsSpan(0, Math.Min(80, header.Length)), data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(80), (uint)mesh.Triangles.Length);
        for (int i = 0; i < mesh.Triangles.Length; i++)
        {
            var span = data.AsSpan(84 + 50 * i);
            var t = mesh.Triangles[i];
            Write(span, mesh.NormalOf(i));
            Write(span[12..], mesh.Vertices[t.A]);
            Write(span[24..], mesh.Vertices[t.B]);
            Write(span[36..], mesh.Vertices[t.C]);
        }

        return data;
    }

    public static string ToAscii(Mesh mesh, string name = "sample")
    {
        var text = new StringBuilder().Append("solid ").Append(name).Append('\n');
        for (int i = 0; i < mesh.Triangles.Length; i++)
        {
            var t = mesh.Triangles[i];
            text.Append("  facet normal ").Append(Format(mesh.NormalOf(i))).Append("\n    outer loop\n");
            foreach (int v in (int[])[t.A, t.B, t.C])
            {
                text.Append("      vertex ").Append(Format(mesh.Vertices[v])).Append('\n');
            }

            text.Append("    endloop\n  endfacet\n");
        }

        return text.Append("endsolid ").Append(name).Append('\n').ToString();
    }

    public static string ToObj(Mesh mesh)
    {
        var text = new StringBuilder("# LayerSmith sample\n");
        foreach (var v in mesh.Vertices)
        {
            text.Append("v ").Append(Format(v)).Append('\n');
        }

        foreach (var t in mesh.Triangles)
        {
            text.Append(CultureInfo.InvariantCulture, $"f {t.A + 1} {t.B + 1} {t.C + 1}\n");
        }

        return text.ToString();
    }

    private static string Format(Vec3 v) => string.Create(CultureInfo.InvariantCulture, $"{v.X:R} {v.Y:R} {v.Z:R}");

    private static void Write(Span<byte> span, Vec3 v)
    {
        BinaryPrimitives.WriteSingleLittleEndian(span, (float)v.X);
        BinaryPrimitives.WriteSingleLittleEndian(span[4..], (float)v.Y);
        BinaryPrimitives.WriteSingleLittleEndian(span[8..], (float)v.Z);
    }
}
