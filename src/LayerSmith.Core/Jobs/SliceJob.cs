using System.Runtime.ExceptionServices;
using System.Text;
using LayerSmith.Core.Gcode;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;
using LayerSmith.Core.Timing;
using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Core.Jobs;

/// <summary>切片工作的輸入。Models 為已套用擺放位置的模型。</summary>
public sealed record SliceRequest(
    IReadOnlyList<RepairedModel> Models, PrintSettings Settings, PrinterProfile Printer, MaterialProfile Material);

public enum SliceIssueKind
{
    /// <summary>輪廓無法封閉，禁止輸出。</summary>
    OpenContour,

    /// <summary>沒有任何可列印的路徑，禁止輸出。</summary>
    NothingToPrint,
    ThinWall,
    SharpCorner,
    MissingSupport,
    SmallOverhang,
    JoinedGap,
}

/// <summary>某一層的數值：薄壁與支撐為面積（mm²），開口為寬度（mm）。</summary>
public readonly record struct LayerMeasure(int Layer, double Value);

public sealed record SliceIssue(SliceIssueKind Kind, string Message, IReadOnlyList<LayerMeasure> Layers)
{
    public bool BlocksExport => Kind is SliceIssueKind.OpenContour or SliceIssueKind.NothingToPrint;
}

/// <summary>切片結果。ExportError 不為 null 時不得輸出。</summary>
public sealed record SliceOutcome(
    SliceRequest Request, LayerInfo[] Layers, LayerToolpaths[] Toolpaths, PrintPlan Plan, double Seconds, IReadOnlyList<SliceIssue> Issues)
{
    public double FilamentMm => Plan.FilamentMm;
    public double WeightGrams => Request.Material.WeightOf(FilamentMm);
    public string? ExportError => Issues.FirstOrDefault(i => i.BlocksExport)?.Message;
}

/// <summary>串接切層到輸出的完整流程。可在任何執行緒呼叫，可取消。</summary>
public static class SliceJob
{
    private const double MaxExtentMm = 10_000;

    public static SliceOutcome Run(
        SliceRequest request, IProgress<JobProgress>? progress = null, CancellationToken cancellation = default, int? maxThreads = null) =>
        Run(request, new ProgressTracker(progress), exportWeight: 0, cancellation, maxThreads, complete: true);

    /// <summary>把切片結果寫成 G-code。取消或失敗時不留下檔案，也不影響同名舊檔。</summary>
    public static void Export(
        SliceOutcome outcome, string path, IProgress<JobProgress>? progress = null, CancellationToken cancellation = default)
    {
        var tracker = new ProgressTracker(progress);
        Export(outcome, path, tracker, 1, cancellation);
        tracker.Complete();
    }

    /// <summary>切片並直接輸出，進度涵蓋兩個階段。</summary>
    public static SliceOutcome RunAndExport(
        SliceRequest request, string path, IProgress<JobProgress>? progress = null, CancellationToken cancellation = default, int? maxThreads = null)
    {
        const double exportWeight = 0.1;
        var tracker = new ProgressTracker(progress);
        var outcome = Run(request, tracker, exportWeight, cancellation, maxThreads, complete: false);
        Export(outcome, path, tracker, exportWeight, cancellation);
        tracker.Complete();
        return outcome;
    }

    private static SliceOutcome Run(
        SliceRequest request, ProgressTracker progress, double exportWeight, CancellationToken cancellation, int? maxThreads, bool complete)
    {
        Validate(request);
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = maxThreads ?? -1 };
        double share = 1 - exportWeight;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            double height = request.Models.Max(m => m.Mesh.ComputeBounds().Max.Z);
            var layers = LayerSchedule.Create(height, request.Settings.FirstLayerHeight, request.Settings.LayerHeight);

            progress.BeginStage("切層", 0.2 * share, layers.Length);
            var slices = Slicer.Slice(request.Models, layers, options, progress.Step);

            progress.BeginStage("產生路徑", 0.6 * share, layers.Length);
            var toolpaths = ToolpathGenerator.Generate(slices, request.Settings, options, progress.Step);

            progress.BeginStage("安排列印順序", 0.15 * share, 1);
            var plan = PrintPlanner.Create(layers, toolpaths, request.Settings, request.Printer, request.Material, options: options);
            progress.Step();

            cancellation.ThrowIfCancellationRequested();
            progress.BeginStage("估算時間", 0.05 * share, 1);
            double seconds = TimeEstimator.Estimate(plan);
            progress.Step();
            cancellation.ThrowIfCancellationRequested();
            if (complete)
            {
                progress.Complete();
            }

            return new SliceOutcome(request, layers, toolpaths, plan, seconds, SliceIssues.Collect(slices, toolpaths, plan));
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count > 0)
        {
            ExceptionDispatchInfo.Throw(ex.Flatten().InnerExceptions[0]); // 平行迴圈會包一層，還原成原本的錯誤。
            throw;
        }
    }

    private static void Export(SliceOutcome outcome, string path, ProgressTracker progress, double weight, CancellationToken cancellation)
    {
        if (outcome.ExportError is { } error)
        {
            throw new InvalidOperationException($"無法輸出：{error}");
        }

        cancellation.ThrowIfCancellationRequested();
        progress.BeginStage("寫入檔案", weight, outcome.Plan.Layers.Count);
        AtomicFile.Write(path, stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 1 << 16, leaveOpen: true);
            GcodeWriter.Write(writer, outcome.Plan, outcome.Request.Printer, outcome.Request.Material, outcome.Seconds, () =>
            {
                cancellation.ThrowIfCancellationRequested();
                progress.Step();
            });
        }, cancellation);
    }

    private static void Validate(SliceRequest request)
    {
        if (request.Models.Count == 0)
        {
            throw new UserInputException("沒有可切片的模型。");
        }

        string[] errors = [.. request.Settings.Validate(), .. request.Printer.Validate(), .. request.Material.Validate()];
        if (errors.Length > 0)
        {
            throw new UserInputException(string.Join("\n", errors));
        }

        // 及早發現代換名稱錯誤，不要等切完才在輸出時失敗。
        GcodeWriter.ExpandPlaceholders(request.Printer.StartGcode, request.Material);
        GcodeWriter.ExpandPlaceholders(request.Printer.EndGcode, request.Material);

        if (request.Models.Any(m => !(m.Mesh.ComputeBounds() is var b && b.Min.IsWithin(MaxExtentMm) && b.Max.IsWithin(MaxExtentMm))))
        {
            throw new UserInputException($"模型過大或位置過遠（超過 {MaxExtentMm} mm），請先確認單位與縮放比例。");
        }
    }
}

/// <summary>把逐層的警告整理成少數幾項，完整層號與數值保留在 Layers。</summary>
internal static class SliceIssues
{
    public static List<SliceIssue> Collect(SliceResult[] slices, LayerToolpaths[] toolpaths, PrintPlan plan)
    {
        var issues = new List<SliceIssue>();
        Add(SliceIssueKind.OpenContour, OpenGaps(slices, s => s.OpenGaps),
            m => $"{Ranges(m)}的輪廓無法封閉（最大缺口 {Largest(m)} mm），請先用建模軟體修補模型。");
        if (plan.Layers.All(l => l.Paths.Count == 0))
        {
            issues.Add(new SliceIssue(SliceIssueKind.NothingToPrint, "模型太小或太薄，沒有任何可列印的路徑。", []));
        }

        var thin = toolpaths.Where(t => t.Thin is not null).Select(t => t.Thin!).ToArray();
        Add(SliceIssueKind.ThinWall, [.. thin.Where(t => !t.OnlySharpCorners).Select(t => new LayerMeasure(t.Layer, t.AreaMm2))],
            m => $"{Ranges(m)}有太薄而印不出來的部分（單層最多 {Largest(m)} mm²）。");
        Add(SliceIssueKind.SharpCorner, [.. thin.Where(t => t.OnlySharpCorners).Select(t => new LayerMeasure(t.Layer, t.AreaMm2))],
            m => $"{Ranges(m)}的尖角太細，尖端印不出來（單層最多 {Largest(m)} mm²）。");
        Add(SliceIssueKind.MissingSupport, [.. toolpaths.Where(t => t.Unsupported is not null).Select(t => new LayerMeasure(t.Layer, t.Unsupported!.AreaMm2))],
            m => $"{Ranges(m)}有太小而放不下支撐線的區域（單層最多 {Largest(m)} mm²）。");
        Add(SliceIssueKind.SmallOverhang, [.. toolpaths.Where(t => t.Ignored is not null).Select(t => new LayerMeasure(t.Layer, t.Ignored!.AreaMm2))],
            m => $"{Ranges(m)}有很小的懸空處，合計不到 {SupportGenerator.MinOverhangAreaMm2} mm²，沒有加支撐（單層最多 {Largest(m)} mm²）。");
        Add(SliceIssueKind.JoinedGap, OpenGaps(slices, s => s.JoinedGaps),
            m => $"{Ranges(m)}的輪廓有細縫，已自動接合（最大 {Largest(m)} mm）。");
        return issues;

        void Add(SliceIssueKind kind, LayerMeasure[] measures, Func<LayerMeasure[], string> describe)
        {
            if (measures.Length > 0)
            {
                issues.Add(new SliceIssue(kind, describe(measures), measures));
            }
        }
    }

    private static LayerMeasure[] OpenGaps(SliceResult[] slices, Func<SliceResult, IReadOnlyList<ContourGap>> select) =>
        [.. slices.Select((s, i) => (Layer: i, Gaps: select(s))).Where(x => x.Gaps.Count > 0)
            .Select(x => new LayerMeasure(x.Layer, x.Gaps.Max(g => g.WidthMm)))];

    private static string Largest(LayerMeasure[] measures) => measures.Max(m => m.Value).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>把連續層號併成範圍，例如「第 3、10–24 層」。</summary>
    private static string Ranges(LayerMeasure[] measures)
    {
        const int maxRanges = 5;
        var ranges = new List<string>();
        for (int i = 0; i < measures.Length;)
        {
            int j = i;
            while (j + 1 < measures.Length && measures[j + 1].Layer == measures[j].Layer + 1)
            {
                j++;
            }

            ranges.Add(i == j ? $"{measures[i].Layer}" : $"{measures[i].Layer}–{measures[j].Layer}");
            i = j + 1;
        }

        string text = string.Join("、", ranges.Take(maxRanges));
        return ranges.Count > maxRanges ? $"第 {text} 等共 {measures.Length} 層" : $"第 {text} 層";
    }
}
