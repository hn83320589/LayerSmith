namespace LayerSmith.Core.Slicing;

/// <summary>一層的高度範圍，單位為公釐。</summary>
public readonly record struct LayerInfo(int Index, double Bottom, double Height)
{
    /// <summary>切片平面的高度。</summary>
    public double Middle => Bottom + Height / 2;

    /// <summary>列印這一層時噴嘴的高度。</summary>
    public double Top => Bottom + Height;
}

public static class LayerSchedule
{
    private const double HeightToleranceMm = 1e-6;

    /// <summary>第 0 層底部為 0；第 i 層底部為首層高 + (i − 1) × 層高。中間高度低於模型高度才產生該層。</summary>
    public static LayerInfo[] Create(double modelHeight, double firstLayerHeight, double layerHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(firstLayerHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(layerHeight);
        var layers = new List<LayerInfo>();
        while (true)
        {
            int i = layers.Count;
            var layer = i == 0
                ? new LayerInfo(0, 0, firstLayerHeight)
                : new LayerInfo(i, firstLayerHeight + (i - 1) * layerHeight, layerHeight);
            if (!(layer.Middle < modelHeight - HeightToleranceMm))
            {
                return [.. layers];
            }

            layers.Add(layer);
        }
    }
}
