namespace LayerSmith.Core.Settings;

/// <summary>印表機設定檔。長度為公釐，速度為公釐／秒，加速度為公釐／秒²。</summary>
public sealed record PrinterProfile
{
    public string Name { get; init; } = "通用 Marlin 印表機";
    public double BedX { get; init; } = 220;
    public double BedY { get; init; } = 220;
    public double BedZ { get; init; } = 250;
    public double TravelSpeed { get; init; } = 150;
    public double ZSpeed { get; init; } = 10;
    public double Acceleration { get; init; } = 1000;
    public double RetractLength { get; init; } = 0.8;
    public double RetractSpeed { get; init; } = 35;

    /// <summary>空移超過此長度且穿越輪廓時才回抽。</summary>
    public double RetractMinTravel { get; init; } = 1.5;

    public string StartGcode { get; init; } =
        "M140 S{bed_temperature}\nM104 S{nozzle_temperature}\nG28\nM190 S{bed_temperature}\nM109 S{nozzle_temperature}";

    public string EndGcode { get; init; } = "M107\nM104 S0\nM140 S0\nG91\nG1 Z5 F600\nG90\nG28 X0\nM84";

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        Check.Name(errors, Name);
        Check.Range(errors, BedX, 10, 2000, "列印範圍 X");
        Check.Range(errors, BedY, 10, 2000, "列印範圍 Y");
        Check.Range(errors, BedZ, 10, 2000, "列印範圍 Z");
        Check.Range(errors, TravelSpeed, 1, 1000, "空移速度");
        Check.Range(errors, ZSpeed, 0.1, 1000, "Z 軸速度");
        Check.Range(errors, Acceleration, 1, 100000, "加速度");
        Check.Range(errors, RetractLength, 0, 20, "回抽長度");
        Check.Range(errors, RetractSpeed, 1, 200, "回抽速度");
        Check.Range(errors, RetractMinTravel, 0, 1000, "回抽最短空移");
        Check.NotNull(errors, StartGcode, "起始 G-code");
        Check.NotNull(errors, EndGcode, "結束 G-code");
        return errors;
    }
}

/// <summary>材料設定檔。</summary>
public sealed record MaterialProfile
{
    public string Name { get; init; } = "PLA";
    public double FilamentDiameter { get; init; } = 1.75;

    /// <summary>密度，公克／立方公分。</summary>
    public double Density { get; init; } = 1.24;

    public int NozzleTemperature { get; init; } = 205;
    public int BedTemperature { get; init; } = 60;

    /// <summary>流量倍率，1 為標準。</summary>
    public double Flow { get; init; } = 1;

    /// <summary>第二層起的風扇轉速，0 到 1。</summary>
    public double FanSpeed { get; init; } = 1;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        Check.Name(errors, Name);
        Check.Range(errors, FilamentDiameter, 0.5, 5, "線材直徑");
        Check.Range(errors, Density, 0.1, 20, "密度");
        Check.Range(errors, NozzleTemperature, 0, 500, "噴嘴溫度");
        Check.Range(errors, BedTemperature, 0, 200, "底板溫度");
        Check.Range(errors, Flow, 0.1, 3, "流量倍率");
        Check.Range(errors, FanSpeed, 0, 1, "風扇轉速");
        return errors;
    }

    /// <summary>線材長度換算為重量（公克）。</summary>
    public double WeightOf(double filamentMm) => filamentMm * Math.PI * Math.Pow(FilamentDiameter / 2, 2) / 1000 * Density;
}

internal static class Check
{
    public static void Range(List<string> errors, double value, double min, double max, string name)
    {
        if (!(value >= min && value <= max))
        {
            errors.Add($"{name}必須介於 {min} 到 {max}，目前為 {value}。");
        }
    }

    public static void Name(List<string> errors, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add("名稱不可空白。");
        }
    }

    public static void NotNull(List<string> errors, string? value, string name)
    {
        if (value is null)
        {
            errors.Add($"缺少{name}。");
        }
    }
}
