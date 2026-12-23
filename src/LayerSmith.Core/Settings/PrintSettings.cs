namespace LayerSmith.Core.Settings;

/// <summary>切片品質設定。長度為公釐，速度為公釐／秒，角度為度。</summary>
public sealed record PrintSettings
{
    public double FirstLayerHeight { get; init; } = 0.3;
    public double LayerHeight { get; init; } = 0.2;
    public double LineWidth { get; init; } = 0.45;
    public int WallCount { get; init; } = 2;
    public int TopLayers { get; init; } = 4;
    public int BottomLayers { get; init; } = 4;

    /// <summary>內部填充密度，0 到 1。</summary>
    public double InfillDensity { get; init; } = 0.2;

    public bool SupportEnabled { get; init; } = true;

    /// <summary>由垂直方向量起；比此角度更傾斜的面需要支撐。</summary>
    public double SupportAngle { get; init; } = 45;

    public double SupportGap { get; init; } = 0.8;
    public double SupportSpacing { get; init; } = 2.5;

    /// <summary>接縫朝向：0 為 +X、90 為 +Y。</summary>
    public double SeamAngle { get; init; } = 90;

    public double OuterWallSpeed { get; init; } = 30;
    public double InnerWallSpeed { get; init; } = 45;
    public double SolidSpeed { get; init; } = 45;
    public double InfillSpeed { get; init; } = 60;
    public double SupportSpeed { get; init; } = 50;
    public double FirstLayerSpeed { get; init; } = 20;

    /// <summary>檢查設定是否合理；傳回可直接顯示的錯誤訊息。</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        Range(FirstLayerHeight, 0.05, 1, "首層高");
        Range(LayerHeight, 0.05, 1, "層高");
        Range(LineWidth, 0.1, 2, "線寬");
        Range(WallCount, 1, 20, "外牆圈數");
        Range(TopLayers, 0, 100, "上方實心層數");
        Range(BottomLayers, 0, 100, "下方實心層數");
        Range(InfillDensity * 100, 0, 100, "填充密度（%）");
        Range(SupportAngle, 0, 85, "支撐角度");
        Range(SupportGap, 0, 10, "支撐水平間距");
        Range(SupportSpacing, 0.2, 50, "支撐線距");
        Range(SeamAngle, -360, 360, "接縫方向");
        foreach (var (speed, name) in new[]
        {
            (OuterWallSpeed, "外牆速度"), (InnerWallSpeed, "內牆速度"), (SolidSpeed, "實心層速度"),
            (InfillSpeed, "填充速度"), (SupportSpeed, "支撐速度"), (FirstLayerSpeed, "首層速度"),
        })
        {
            Range(speed, 1, 1000, name);
        }

        return errors;

        void Range(double value, double min, double max, string name)
        {
            if (!(value >= min && value <= max))
            {
                errors.Add($"{name}必須介於 {min} 到 {max}，目前為 {value}。");
            }
        }
    }
}
