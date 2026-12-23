using LayerSmith.Core.Toolpaths;

namespace LayerSmith.App.Rendering;

/// <summary>畫面共用的顏色與路徑種類名稱。顏色在淺色底上彼此可辨。</summary>
internal static class Theme
{
    public static readonly Color Canvas = Color.FromArgb(250, 250, 248);
    public static readonly Color Bed = Color.FromArgb(238, 239, 236);
    public static readonly Color Grid = Color.FromArgb(218, 220, 216);
    public static readonly Color BedEdge = Color.FromArgb(140, 145, 140);
    public static readonly Color Accent = Color.FromArgb(0, 95, 135);
    public static readonly Color Selected = Color.FromArgb(214, 232, 240);
    public static readonly Color Panel = Color.FromArgb(245, 246, 244);
    public static readonly Color Ok = Color.FromArgb(20, 115, 60);
    public static readonly Color Error = Color.FromArgb(185, 28, 28);
    public static readonly Color Warning = Color.FromArgb(150, 80, 0);
    public static readonly Color Muted = Color.FromArgb(90, 95, 92);
    public static readonly Color ThinArea = Color.FromArgb(150, 220, 0, 60);
    public static readonly Color UnsupportedArea = Color.FromArgb(150, 255, 120, 0);

    public static readonly IReadOnlyList<PathKind> Kinds =
        [PathKind.OuterWall, PathKind.InnerWall, PathKind.Solid, PathKind.Infill, PathKind.Support, PathKind.Unclassified];

    public static Color ColorOf(PathKind kind) => kind switch
    {
        PathKind.OuterWall => Color.FromArgb(200, 70, 30),
        PathKind.InnerWall => Color.FromArgb(235, 165, 45),
        PathKind.Solid => Color.FromArgb(0, 105, 160),
        PathKind.Infill => Color.FromArgb(95, 165, 85),
        PathKind.Support => Color.FromArgb(145, 110, 180),
        _ => Color.FromArgb(120, 120, 120),
    };

    public static string NameOf(PathKind kind) => kind switch
    {
        PathKind.OuterWall => "外牆",
        PathKind.InnerWall => "內牆",
        PathKind.Solid => "實心層",
        PathKind.Infill => "填充",
        PathKind.Support => "支撐",
        _ => "未分類",
    };
}
