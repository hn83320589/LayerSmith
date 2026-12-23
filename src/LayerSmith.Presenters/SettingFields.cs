using System.Globalization;
using LayerSmith.Core.Settings;

namespace LayerSmith.Presenters;

public enum SettingsPage
{
    Quality,
    Printer,
    Material,
}

public enum FieldKind
{
    Text,
    Toggle,
    Multiline,
}

/// <summary>設定畫面的一個欄位。Error 不為 null 時代表輸入的文字無法解讀。</summary>
public sealed record FieldRow(string Key, string Label, string Hint, FieldKind Kind, string Text, string? Error);

/// <summary>欄位與設定值的對應。Set 傳回 null 代表文字無法解讀。</summary>
internal sealed record SettingField<T>(string Key, string Label, string Hint, FieldKind Kind, Func<T, string> Get, Func<T, string, T?> Set)
    where T : class
{
    public static SettingField<T> Number(string key, string label, string hint, Func<T, double> get, Func<T, double, T> set, double scale = 1) =>
        new(key, label, hint, FieldKind.Text,
            o => Math.Round(get(o) * scale, 6).ToString(CultureInfo.InvariantCulture),
            (o, text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? set(o, v / scale) : null);

    public static SettingField<T> Integer(string key, string label, string hint, Func<T, int> get, Func<T, int, T> set) =>
        new(key, label, hint, FieldKind.Text,
            o => get(o).ToString(CultureInfo.InvariantCulture),
            (o, text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? set(o, v) : null);

    public static SettingField<T> Toggle(string key, string label, string hint, Func<T, bool> get, Func<T, bool, T> set) =>
        new(key, label, hint, FieldKind.Toggle, o => get(o) ? bool.TrueString : bool.FalseString, (o, text) => set(o, bool.Parse(text)));

    public static SettingField<T> String(string key, string label, string hint, Func<T, string> get, Func<T, string, T> set, FieldKind kind = FieldKind.Text) =>
        new(key, label, hint, kind, get, (o, text) => set(o, text.ReplaceLineEndings("\n")));
}

internal static class SettingFields
{
    public static readonly SettingField<PrintSettings>[] Quality =
    [
        SettingField<PrintSettings>.Number("LayerHeight", "層高（mm）", "越小越細緻，但越慢", s => s.LayerHeight, (s, v) => s with { LayerHeight = v }),
        SettingField<PrintSettings>.Number("FirstLayerHeight", "首層高（mm）", "略厚較容易黏住底板", s => s.FirstLayerHeight, (s, v) => s with { FirstLayerHeight = v }),
        SettingField<PrintSettings>.Number("LineWidth", "線寬（mm）", "通常略大於噴嘴直徑", s => s.LineWidth, (s, v) => s with { LineWidth = v }),
        SettingField<PrintSettings>.Integer("WallCount", "外牆圈數", "越多越堅固", s => s.WallCount, (s, v) => s with { WallCount = v }),
        SettingField<PrintSettings>.Number("InfillDensity", "填充密度（%）", "0 為空心，100 為全實心", s => s.InfillDensity, (s, v) => s with { InfillDensity = v }, 100),
        SettingField<PrintSettings>.Integer("TopLayers", "上方實心層數", "太少時頂面會破洞", s => s.TopLayers, (s, v) => s with { TopLayers = v }),
        SettingField<PrintSettings>.Integer("BottomLayers", "下方實心層數", "", s => s.BottomLayers, (s, v) => s with { BottomLayers = v }),
        SettingField<PrintSettings>.Toggle("SupportEnabled", "產生支撐", "替懸空的部分加上可拆除的支架", s => s.SupportEnabled, (s, v) => s with { SupportEnabled = v }),
        SettingField<PrintSettings>.Number("SupportAngle", "支撐角度（度）", "由垂直方向量起，比這更斜才加支撐", s => s.SupportAngle, (s, v) => s with { SupportAngle = v }),
        SettingField<PrintSettings>.Number("SupportGap", "支撐水平間距（mm）", "越大越好拆", s => s.SupportGap, (s, v) => s with { SupportGap = v }),
        SettingField<PrintSettings>.Number("SupportSpacing", "支撐線距（mm）", "越小支撐越密", s => s.SupportSpacing, (s, v) => s with { SupportSpacing = v }),
        SettingField<PrintSettings>.Number("SeamAngle", "接縫方向（度）", "0 為右側、90 為後側", s => s.SeamAngle, (s, v) => s with { SeamAngle = v }),
        SettingField<PrintSettings>.Number("OuterWallSpeed", "外牆速度（mm/s）", "慢一點表面較漂亮", s => s.OuterWallSpeed, (s, v) => s with { OuterWallSpeed = v }),
        SettingField<PrintSettings>.Number("InnerWallSpeed", "內牆速度（mm/s）", "", s => s.InnerWallSpeed, (s, v) => s with { InnerWallSpeed = v }),
        SettingField<PrintSettings>.Number("SolidSpeed", "實心層速度（mm/s）", "", s => s.SolidSpeed, (s, v) => s with { SolidSpeed = v }),
        SettingField<PrintSettings>.Number("InfillSpeed", "填充速度（mm/s）", "", s => s.InfillSpeed, (s, v) => s with { InfillSpeed = v }),
        SettingField<PrintSettings>.Number("SupportSpeed", "支撐速度（mm/s）", "", s => s.SupportSpeed, (s, v) => s with { SupportSpeed = v }),
        SettingField<PrintSettings>.Number("FirstLayerSpeed", "首層速度（mm/s）", "慢一點較容易黏住底板", s => s.FirstLayerSpeed, (s, v) => s with { FirstLayerSpeed = v }),
    ];

    public static readonly SettingField<PrinterProfile>[] Printer =
    [
        SettingField<PrinterProfile>.String("Name", "名稱", "", p => p.Name, (p, v) => p with { Name = v }),
        SettingField<PrinterProfile>.Number("BedX", "列印範圍 寬（mm）", "左右方向 X", p => p.BedX, (p, v) => p with { BedX = v }),
        SettingField<PrinterProfile>.Number("BedY", "列印範圍 深（mm）", "前後方向 Y", p => p.BedY, (p, v) => p with { BedY = v }),
        SettingField<PrinterProfile>.Number("BedZ", "列印範圍 高（mm）", "", p => p.BedZ, (p, v) => p with { BedZ = v }),
        SettingField<PrinterProfile>.Number("TravelSpeed", "空移速度（mm/s）", "不出料時的移動速度", p => p.TravelSpeed, (p, v) => p with { TravelSpeed = v }),
        SettingField<PrinterProfile>.Number("ZSpeed", "Z 軸速度（mm/s）", "", p => p.ZSpeed, (p, v) => p with { ZSpeed = v }),
        SettingField<PrinterProfile>.Number("Acceleration", "加速度（mm/s²）", "用於估算時間", p => p.Acceleration, (p, v) => p with { Acceleration = v }),
        SettingField<PrinterProfile>.Number("RetractLength", "回抽長度（mm）", "減少牽絲；遠端擠出機約 4–6", p => p.RetractLength, (p, v) => p with { RetractLength = v }),
        SettingField<PrinterProfile>.Number("RetractSpeed", "回抽速度（mm/s）", "", p => p.RetractSpeed, (p, v) => p with { RetractSpeed = v }),
        SettingField<PrinterProfile>.Number("RetractMinTravel", "回抽最短空移（mm）", "空移比這短就不回抽", p => p.RetractMinTravel, (p, v) => p with { RetractMinTravel = v }),
        SettingField<PrinterProfile>.String("StartGcode", "起始 G-code", "可用 {nozzle_temperature}、{bed_temperature}", p => p.StartGcode, (p, v) => p with { StartGcode = v }, FieldKind.Multiline),
        SettingField<PrinterProfile>.String("EndGcode", "結束 G-code", "", p => p.EndGcode, (p, v) => p with { EndGcode = v }, FieldKind.Multiline),
    ];

    public static readonly SettingField<MaterialProfile>[] Material =
    [
        SettingField<MaterialProfile>.String("Name", "名稱", "", m => m.Name, (m, v) => m with { Name = v }),
        SettingField<MaterialProfile>.Number("FilamentDiameter", "線材直徑（mm）", "常見為 1.75", m => m.FilamentDiameter, (m, v) => m with { FilamentDiameter = v }),
        SettingField<MaterialProfile>.Number("Density", "密度（g/cm³）", "用於換算重量", m => m.Density, (m, v) => m with { Density = v }),
        SettingField<MaterialProfile>.Integer("NozzleTemperature", "噴嘴溫度（°C）", "請參考線材標示", m => m.NozzleTemperature, (m, v) => m with { NozzleTemperature = v }),
        SettingField<MaterialProfile>.Integer("BedTemperature", "底板溫度（°C）", "", m => m.BedTemperature, (m, v) => m with { BedTemperature = v }),
        SettingField<MaterialProfile>.Number("Flow", "流量倍率（%）", "100 為標準", m => m.Flow, (m, v) => m with { Flow = v }, 100),
        SettingField<MaterialProfile>.Number("FanSpeed", "風扇轉速（%）", "第二層起生效", m => m.FanSpeed, (m, v) => m with { FanSpeed = v }, 100),
    ];
}
