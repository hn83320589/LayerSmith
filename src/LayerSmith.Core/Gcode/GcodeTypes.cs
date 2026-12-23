using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Core.Gcode;

public sealed class GcodeFormatException(string message) : UserInputException(message);

/// <summary>註解標記。種類名稱沿用 Cura 的寫法，常見檢視器可直接辨識並著色。</summary>
internal static class GcodeMarkers
{
    public const string Layer = ";LAYER:";
    public const string Type = ";TYPE:";
    public const string StartBegin = ";START_GCODE_BEGIN";
    public const string StartEnd = ";START_GCODE_END";
    public const string EndBegin = ";END_GCODE_BEGIN";
    public const string EndEnd = ";END_GCODE_END";
    public const string Acceleration = ";ACCELERATION:";

    public static string NameOf(PathKind kind) => kind switch
    {
        PathKind.OuterWall => "WALL-OUTER",
        PathKind.InnerWall => "WALL-INNER",
        PathKind.Solid => "SKIN",
        PathKind.Infill => "FILL",
        PathKind.Support => "SUPPORT",
        _ => "CUSTOM",
    };

    public static PathKind KindOf(ReadOnlySpan<char> name) => name.Trim().ToString().ToUpperInvariant() switch
    {
        "WALL-OUTER" or "EXTERNAL PERIMETER" or "OUTER WALL" => PathKind.OuterWall,
        "WALL-INNER" or "PERIMETER" or "INNER WALL" => PathKind.InnerWall,
        "SKIN" or "SOLID INFILL" or "TOP SOLID INFILL" or "TOP SURFACE" or "BOTTOM SURFACE" or "INTERNAL SOLID INFILL" => PathKind.Solid,
        "FILL" or "INTERNAL INFILL" or "SPARSE INFILL" => PathKind.Infill,
        "SUPPORT" or "SUPPORT-INTERFACE" or "SUPPORT MATERIAL" or "SUPPORT MATERIAL INTERFACE" => PathKind.Support,
        _ => PathKind.Unclassified,
    };
}
