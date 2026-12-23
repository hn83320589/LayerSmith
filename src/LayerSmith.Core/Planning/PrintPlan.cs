using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Core.Planning;

/// <summary>輸出座標，單位為 0.001 mm，與 G-code 的 3 位小數一致。</summary>
public readonly record struct GridPoint(int X, int Y)
{
    public const double UnitsPerMm = 1000;

    public double XMm => X / UnitsPerMm;
    public double YMm => Y / UnitsPerMm;

    public double DistanceTo(GridPoint other)
    {
        double dx = (double)X - other.X, dy = (double)Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy) / UnitsPerMm;
    }
}

/// <summary>一條連續擠出的路徑。封閉路徑的最後一點等於第一點。</summary>
public sealed record PlannedPath(PathKind Kind, GridPoint[] Points, int Feed, bool RetractBefore, double FilamentMm)
{
    public bool IsClosed => Points.Length > 2 && Points[0] == Points[^1];

    public double LengthMm
    {
        get
        {
            double sum = 0;
            for (int i = 1; i < Points.Length; i++)
            {
                sum += Points[i - 1].DistanceTo(Points[i]);
            }

            return sum;
        }
    }
}

/// <summary>Z 的單位為 0.001 mm。</summary>
public sealed record PlannedLayer(int Index, int Z, IReadOnlyList<PlannedPath> Paths);

/// <summary>
/// 完整的列印計畫。預覽、估時、G-code 輸出都讀取同一份，彼此不會不一致。
/// 進給速度的單位為公釐／分，與 G-code 的 F 相同。
/// </summary>
public sealed record PrintPlan(IReadOnlyList<PlannedLayer> Layers, MotionSettings Motion)
{
    public double FilamentMm => Layers.Sum(l => l.Paths.Sum(p => p.FilamentMm));

    /// <summary>所有空移的總長，不含 Z 軸移動。</summary>
    public double TravelMm
    {
        get
        {
            double sum = 0;
            var position = default(GridPoint);
            foreach (var path in Layers.SelectMany(l => l.Paths))
            {
                sum += position.DistanceTo(path.Points[0]);
                position = path.Points[^1];
            }

            return sum;
        }
    }
}

/// <summary>與路徑無關的動作參數。</summary>
public sealed record MotionSettings(int TravelFeed, int ZFeed, int RetractFeed, double RetractMm, double Acceleration);
