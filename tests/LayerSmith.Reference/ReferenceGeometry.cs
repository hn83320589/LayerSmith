namespace LayerSmith.Reference;

/// <summary>
/// 直接由三角形計算的體積與截面積。輸入為攤平的座標，每個三角形 9 個數字。
/// 不建立邊表、不串接輪廓、不使用多邊形函式庫。
/// </summary>
public static class ReferenceGeometry
{
    /// <summary>散度定理：體積 = Σ（三角形在 XY 的有號投影面積 × 平均高度）。</summary>
    public static double Volume(double[] soup)
    {
        double sum = 0;
        for (int i = 0; i < soup.Length; i += 9)
        {
            double projected = ((soup[i + 3] - soup[i]) * (soup[i + 7] - soup[i + 1]) -
                                (soup[i + 6] - soup[i]) * (soup[i + 4] - soup[i + 1])) / 2;
            sum += projected * (soup[i + 2] + soup[i + 5] + soup[i + 8]) / 3;
        }

        return sum;
    }

    /// <summary>
    /// 平面 z 上的截面積。每個三角形貢獻一段線，方向由外法向量決定（ẑ × n），
    /// 再以格林定理累加 ½(x₁y₂ − x₂y₁)。
    /// </summary>
    public static double SectionArea(double[] soup, double z)
    {
        double sum = 0;
        Span<double> hit = stackalloc double[6];
        double ox = soup[0], oy = soup[1];
        for (int i = 0; i < soup.Length; i += 9)
        {
            int hits = 0;
            for (int e = 0; e < 3; e++)
            {
                int p = i + e * 3, q = i + (e + 1) % 3 * 3;
                if (soup[p + 2] >= z == soup[q + 2] >= z)
                {
                    continue;
                }

                double t = (z - soup[p + 2]) / (soup[q + 2] - soup[p + 2]);
                hit[hits++] = soup[p] + t * (soup[q] - soup[p]) - ox;
                hit[hits++] = soup[p + 1] + t * (soup[q + 1] - soup[p + 1]) - oy;
            }

            if (hits != 4)
            {
                continue;
            }

            double ux = soup[i + 3] - soup[i], uy = soup[i + 4] - soup[i + 1], uz = soup[i + 5] - soup[i + 2];
            double vx = soup[i + 6] - soup[i], vy = soup[i + 7] - soup[i + 1], vz = soup[i + 8] - soup[i + 2];
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz;
            double along = -ny * (hit[2] - hit[0]) + nx * (hit[3] - hit[1]);
            sum += Math.Sign(along) * (hit[0] * hit[3] - hit[2] * hit[1]) / 2;
        }

        return sum;
    }
}
