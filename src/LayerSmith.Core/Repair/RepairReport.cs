using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Repair;

public enum IssueKind
{
    DuplicateVertices,
    DegenerateTriangles,
    InconsistentOrientation,
    Hole,
    NonManifoldEdges,
    UnorientableShell,
    InvertedShell,
    MultipleShells,
    CavityShell,
    OverlappingShells,
    AmbiguousNesting,
}

public enum IssueStatus
{
    /// <summary>已自動修復。</summary>
    Fixed,

    /// <summary>無法自動修復，需要使用者處理。</summary>
    NotFixed,

    /// <summary>不是錯誤，但使用者應該知道。</summary>
    Information,
}

/// <summary>一項檢查結果。Locations 的每個元素是一段折線，供 3D 畫面標示。</summary>
public sealed record MeshIssue(IssueKind Kind, IssueStatus Status, int Count, string Message, IReadOnlyList<Vec3[]> Locations);

/// <summary>檢查數量與逐項說明。數量皆為修復前的狀態。</summary>
public sealed record RepairReport
{
    public required int MergedVertices { get; init; }
    public required int DegenerateTriangles { get; init; }
    public required int InconsistentTriangles { get; init; }
    public required int Holes { get; init; }
    public required int FilledHoles { get; init; }
    public required int NonManifoldEdges { get; init; }
    public required int Shells { get; init; }
    public required int Cavities { get; init; }
    public required IReadOnlyList<MeshIssue> Issues { get; init; }

    public bool HasUnfixedIssues => Issues.Any(i => i.Status == IssueStatus.NotFixed);
}

/// <summary>一個獨立的殼。Depth 為巢狀深度，偶數為實體、奇數為空腔。</summary>
public sealed record Shell(int TriangleCount, int Depth, bool IsClosed, double SignedVolume)
{
    public bool IsCavity => Depth % 2 == 1;
}

/// <summary>
/// 修復後的模型。EdgeIds 為每個半邊所屬的邊編號，相鄰三角形共用同一編號；
/// 破洞邊與非流形邊各自獨立。
/// </summary>
public sealed record RepairedModel(Mesh Mesh, int[] ShellOf, IReadOnlyList<Shell> Shells, int[] EdgeIds, RepairReport Report)
{
    /// <summary>實體體積；空腔以負值計入。重疊的殼會重複計算。</summary>
    public double Volume => Shells.Sum(s => s.SignedVolume);
}
