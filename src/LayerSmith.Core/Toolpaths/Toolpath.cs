using Clipper2Lib;
using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Toolpaths;

public enum PathKind
{
    OuterWall,
    InnerWall,
    Solid,
    Infill,
    Support,

    /// <summary>讀回他牌 G-code 時無法辨識的種類。</summary>
    Unclassified,
}

/// <summary>尚未排序的列印路徑。Group 為所屬島嶼，同一島嶼盡量連續列印；支撐固定為 −1。</summary>
public sealed record Toolpath(PathKind Kind, bool IsClosed, Point64[] Points, int Group);

/// <summary>某層中太薄而印不出來的部分。</summary>
public sealed record ThinArea(int Layer, double AreaMm2, bool OnlySharpCorners, Region Region);

/// <summary>某層中沒有支撐的懸空範圍。</summary>
public sealed record UnsupportedArea(int Layer, double AreaMm2, Region Region);

/// <summary>
/// 一層的路徑與各區域，依產生順序排列。Unsupported 為放不下支撐線、下方也沒有支撐線可以依靠的支撐區域；
/// Ignored 為合計面積太小而不加支撐的懸空範圍。
/// </summary>
public sealed record LayerToolpaths(
    int Layer, IReadOnlyList<Toolpath> Paths, Region Contours, Region Solid, Region Sparse, Region Support,
    ThinArea? Thin, UnsupportedArea? Unsupported, UnsupportedArea? Ignored = null);
