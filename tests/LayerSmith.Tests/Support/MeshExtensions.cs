using LayerSmith.Core.Geometry;

namespace LayerSmith.Tests.Support;

public static class MeshExtensions
{
    /// <summary>攤平成參考實作使用的座標陣列。</summary>
    public static double[] ToSoup(this Mesh mesh)
    {
        var soup = new double[mesh.Triangles.Length * 9];
        int i = 0;
        foreach (var t in mesh.Triangles)
        {
            foreach (int index in (ReadOnlySpan<int>)[t.A, t.B, t.C])
            {
                var v = mesh.Vertices[index];
                soup[i++] = v.X;
                soup[i++] = v.Y;
                soup[i++] = v.Z;
            }
        }

        return soup;
    }

    public static void AssertRelative(double expected, double actual, double tolerance)
    {
        double error = Math.Abs(actual - expected) / Math.Max(Math.Abs(expected), 1e-300);
        Assert.True(error <= tolerance, $"預期 {expected:R}，實際 {actual:R}，相對誤差 {error:E3} > {tolerance:E1}");
    }
}
