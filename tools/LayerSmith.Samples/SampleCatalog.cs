using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Repair;

namespace LayerSmith.Samples;

public sealed record ExpectedArea(int Layer, double AreaMm2);

public sealed record ExpectedIssue(IssueKind Kind, IssueStatus Status, int Count);

public sealed record ExpectedWarning(SliceIssueKind Kind, int FirstLayer, int LastLayer, double? MaxValue = null);

/// <summary>
/// 範例模型與預期結果，使用預設設定（首層 0.3、層高 0.2、線寬 0.45）。
/// Volume 為聯集後的實際體積；ShellVolume 為各殼體積加總，重疊處會重複計算。
/// 數值由尺寸手算；球體以正多邊形截面與平截頭體公式計算，大型模型由參考實作計算。無法修復的模型體積記為 0。
/// </summary>
public sealed record Sample(
    string FileName, string Description, Func<Mesh> Create, int Layers, double Volume, ExpectedArea[] Areas,
    ExpectedIssue[] Repairs, ExpectedWarning[] Warnings)
{
    public double? ShellVolume { get; init; }
    public LengthUnit Unit { get; init; } = LengthUnit.Millimeter;
    public bool CanExport { get; init; } = true;
    public bool HasSupport { get; init; }

    /// <summary>檔案過大，不納入版本控制。</summary>
    public bool IsLarge { get; init; }

    public byte[] ToFile() => FileName.EndsWith(".obj", StringComparison.Ordinal)
        ? System.Text.Encoding.UTF8.GetBytes(StlWriter.ToObj(Create()))
        : StlWriter.ToBinary(Create(), "solid LayerSmith sample"); // 刻意以 solid 開頭，驗證二進位判別。
}

public static class SampleCatalog
{
    public static IReadOnlyList<Sample> All { get; } =
    [
        new("cube.stl", "20 mm 方塊", () => ModelFactory.Cube(20), 99, 8000,
            [new(0, 400), new(50, 400), new(98, 400)], [], []),
        new("sphere.stl", "直徑 20 mm 球體", () => ModelFactory.Sphere(10), 99, 4181.3192,
            [new(10, 122.6436), new(48, 313.5241)], [], []) { HasSupport = true },
        new("hollow-cube.stl", "含 10 mm 空腔的方塊", ModelFactory.HollowCube, 99, 7000,
            [new(10, 400), new(50, 300)],
            [new(IssueKind.MultipleShells, IssueStatus.Information, 2), new(IssueKind.CavityShell, IssueStatus.Information, 1)], []) { HasSupport = true },
        new("stairs.stl", "四階階梯", ModelFactory.Stairs, 99, 10000,
            [new(10, 800), new(30, 600), new(60, 400), new(90, 200)], [], []),
        new("overhang-45.stl", "45° 斜面，不需支撐", () => ModelFactory.Overhang(45), 74, 6750,
            [new(50, 504)], [], []),
        new("overhang-60.stl", "60° 斜面，需要支撐", () => ModelFactory.Overhang(60), 74, 8397.1143,
            [new(50, 653.3384)], [], []) { HasSupport = true },
        new("thin-wall.stl", "底座上的 0.3 mm 薄片，窄於線寬", ModelFactory.ThinWall, 59, 660,
            [new(5, 300), new(30, 6)],
            [new(IssueKind.MultipleShells, IssueStatus.Information, 2), new(IssueKind.OverlappingShells, IssueStatus.Information, 1)],
            [new(SliceIssueKind.ThinWall, 10, 58, 6)]) { ShellVolume = 666 },
        new("overlapping-shells.stl", "兩個重疊的方塊", ModelFactory.OverlappingShells, 49, 7000,
            [new(20, 700)],
            [new(IssueKind.MultipleShells, IssueStatus.Information, 2), new(IssueKind.OverlappingShells, IssueStatus.Information, 1)], []) { ShellVolume = 8000 },
        new("hole.stl", "缺少頂面的方塊", ModelFactory.CubeWithHole, 99, 8000,
            [new(50, 400)], [new(IssueKind.Hole, IssueStatus.Fixed, 1)], []),
        new("flipped.stl", "五分之一的面內外相反的球體", ModelFactory.PartlyFlipped, 99, 4121.9417,
            [new(48, 310.9160)], [new(IssueKind.InconsistentOrientation, IssueStatus.Fixed, 192)], []) { HasSupport = true },
        new("t-cantilever.stl", "T 形懸臂，兩側需要支撐", ModelFactory.TCantilever, 124, 6000,
            [new(50, 150), new(110, 600)], [], []) { HasSupport = true },
        new("islands.stl", "同一底板上的九座島嶼", ModelFactory.Islands, 69, 9608,
            [new(5, 2500), new(20, 576), new(60, 128)],
            [new(IssueKind.MultipleShells, IssueStatus.Information, 10), new(IssueKind.OverlappingShells, IssueStatus.Information, 9)], []) { ShellVolume = 10184 },
        new("large-hole.stl", "側面大開口的球體，無法自動修復，禁止輸出", ModelFactory.SphereWithLargeHole, 99, 0,
            [], [new(IssueKind.Hole, IssueStatus.NotFixed, 1)], [new(SliceIssueKind.OpenContour, 9, 89)]) { CanExport = false, HasSupport = true },
        new("stairs-inch.obj", "以英吋為單位的 OBJ 階梯", () => ModelFactory.Stairs().Map(v => v * (1 / 25.4)), 99, 10000,
            [new(10, 800), new(90, 200)], [], []) { Unit = LengthUnit.Inch },
        new("large-500k.stl", "50 萬個三角形、500 層的曲面模型", ModelFactory.Large, 500, 525603.7759,
            [new(100, 5070.9794), new(250, 7879.2200)], [], []) { IsLarge = true, HasSupport = true },
    ];
}
