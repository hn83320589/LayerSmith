using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Placement;

/// <summary>替新匯入的模型找一個不與其他模型相碰、又最靠近底板中央的位置。</summary>
public static class SpotFinder
{
    public const double GapMm = 5;
    private const double StepMm = 5;

    /// <summary>找不到空位時傳回底板中央，並由重疊警告提醒使用者。</summary>
    public static (double X, double Y) Find(Vec3 size, IReadOnlyList<Bounds3> occupied, BuildVolume volume)
    {
        double centerX = volume.X / 2, centerY = volume.Y / 2;
        int stepsX = (int)((volume.X - size.X) / 2 / StepMm), stepsY = (int)((volume.Y - size.Y) / 2 / StepMm);
        if (size.X > volume.X || size.Y > volume.Y)
        {
            return (centerX, centerY);
        }

        var candidates =
            from i in Enumerable.Range(-stepsX, 2 * stepsX + 1)
            from j in Enumerable.Range(-stepsY, 2 * stepsY + 1)
            orderby i * i + j * j, j, i
            select (X: centerX + i * StepMm, Y: centerY + j * StepMm);
        foreach (var (x, y) in candidates)
        {
            if (occupied.All(IsClear))
            {
                return (x, y);
            }

            bool IsClear(Bounds3 b) =>
                x + size.X / 2 + GapMm <= b.Min.X || x - size.X / 2 - GapMm >= b.Max.X ||
                y + size.Y / 2 + GapMm <= b.Min.Y || y - size.Y / 2 - GapMm >= b.Max.Y;
        }

        return (centerX, centerY);
    }
}
