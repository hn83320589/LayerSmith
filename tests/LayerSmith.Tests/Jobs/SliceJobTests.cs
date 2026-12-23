using LayerSmith.Core;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LayerSmith.Core.Gcode;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Samples;

namespace LayerSmith.Tests.Jobs;

/// <summary>每個測試使用自己的暫存資料夾，結束時刪除。</summary>
public abstract class FolderTest : IDisposable
{
    protected string Folder { get; } = Directory.CreateTempSubdirectory("layersmith-test-").FullName;

    public void Dispose()
    {
        Directory.Delete(Folder, recursive: true);
        GC.SuppressFinalize(this);
    }
}

/// <summary>同步記錄進度；可在第 n 次回報時觸發動作。</summary>
internal sealed class ProgressRecorder(Action<int>? onReport = null) : IProgress<JobProgress>
{
    public List<JobProgress> Reports { get; } = [];

    public void Report(JobProgress value)
    {
        Reports.Add(value);
        onReport?.Invoke(Reports.Count);
    }
}

public class SliceJobTests : FolderTest
{
    private static SliceRequest Request(Mesh mesh, PrintSettings? settings = null) =>
        new([MeshRepairer.Repair(mesh)], settings ?? new PrintSettings(), new PrinterProfile(), new MaterialProfile());

    [Fact]
    public void Output_IsIdenticalForAnyThreadCount()
    {
        var hashes = new List<string>();
        foreach (int threads in new[] { 1, 2, 3, 8, 24, 1 })
        {
            string path = Path.Combine(Folder, $"{hashes.Count}.gcode");
            SliceJob.RunAndExport(Request(ModelFactory.Combine(ModelFactory.Islands(), ModelFactory.Sphere(10))), path, maxThreads: threads);
            hashes.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        }

        Assert.Single(hashes.Distinct());
    }

    [Fact]
    public void Progress_IncreasesStrictlyFromZeroToOne()
    {
        var progress = new ProgressRecorder();
        SliceJob.RunAndExport(Request(ModelFactory.Sphere(10)), Path.Combine(Folder, "a.gcode"), progress);
        var values = progress.Reports.Select(r => r.Fraction).ToArray();
        Assert.Equal(0, values[0]);
        Assert.Equal(1, values[^1]);
        Assert.All(values.Zip(values.Skip(1)), pair => Assert.True(pair.Second > pair.First));
        Assert.Equal(["切層", "產生路徑", "安排列印順序", "估算時間", "寫入檔案"], progress.Reports.Select(r => r.Stage).Distinct());
    }

    [Fact]
    public void CancellingAtAnyPoint_LeavesNoOutputAndKeepsTheOldFile()
    {
        string path = Path.Combine(Folder, "model.gcode");
        var request = Request(ModelFactory.Overhang(60), new PrintSettings { LayerHeight = 0.5, FirstLayerHeight = 0.5 });
        var full = new ProgressRecorder();
        SliceJob.RunAndExport(request, path, full);
        Assert.True(full.Reports.Count > 80);

        File.WriteAllText(path, "舊檔內容");
        for (int stopAt = 1; stopAt < full.Reports.Count; stopAt++) // 最後一次回報（100%）代表已經完成。
        {
            using var source = new CancellationTokenSource();
            var progress = new ProgressRecorder(count =>
            {
                if (count == stopAt)
                {
                    source.Cancel();
                }
            });
            Assert.ThrowsAny<OperationCanceledException>(() => SliceJob.RunAndExport(request, path, progress, source.Token));
            Assert.Equal([path], Directory.GetFiles(Folder));
            Assert.Equal("舊檔內容", File.ReadAllText(path));
        }
    }

    [Fact]
    public void AlreadyCancelled_CreatesNothing()
    {
        Assert.ThrowsAny<OperationCanceledException>(() =>
            SliceJob.RunAndExport(Request(ModelFactory.Cube(5)), Path.Combine(Folder, "a.gcode"), cancellation: new CancellationToken(true)));
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public void OpenContours_BlockExport()
    {
        var outcome = SliceJob.Run(Request(ModelFactory.SphereWithLargeHole()));
        Assert.Contains("無法封閉", outcome.ExportError);
        Assert.Throws<InvalidOperationException>(() => SliceJob.Export(outcome, Path.Combine(Folder, "a.gcode")));
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public void ModelThinnerThanTheLine_BlocksExportWithReason()
    {
        var outcome = SliceJob.Run(Request(ModelFactory.Box(default, new(20, 0.2, 5))));
        Assert.Contains(outcome.Issues, i => i.Kind == SliceIssueKind.NothingToPrint);
        Assert.Contains(outcome.Issues, i => i.Kind == SliceIssueKind.ThinWall);
        Assert.NotNull(outcome.ExportError);
    }

    [Fact]
    public void FlatModel_BlocksExportWithReason() =>
        Assert.NotNull(SliceJob.Run(Request(ModelFactory.Box(default, new(20, 20, 0.1)))).ExportError);

    [Fact]
    public void SmallOverhang_WithoutSupport_IsListed()
    {
        // 側面凸出 1 × 0.9 mm 的小塊：扣掉 0.2 mm 後懸空 0.72 mm²。
        var mesh = ModelFactory.Combine(ModelFactory.Cube(20), ModelFactory.Box(new(19, 5, 10), new(21, 5.9, 12)));
        var issue = Assert.Single(SliceJob.Run(Request(mesh)).Issues);
        Assert.Equal(SliceIssueKind.SmallOverhang, issue.Kind);
        Assert.Contains("0.72", issue.Message);
        Assert.False(issue.BlocksExport);
    }

    [Fact]
    public void ThinWalls_ListLayersAndAreas()
    {
        var issue = Assert.Single(SliceJob.Run(Request(ModelFactory.ThinWall())).Issues);
        Assert.Equal(SliceIssueKind.ThinWall, issue.Kind);
        Assert.Contains("58 層", issue.Message);
        Assert.Contains("6.00 mm²", issue.Message);
        Assert.All(issue.Layers, l => Assert.Equal(6, l.Value, 0.3));
    }

    [Fact]
    public void InvalidInput_IsRejectedWithReason()
    {
        var request = Request(ModelFactory.Cube(5));
        Assert.Throws<UserInputException>(() => SliceJob.Run(request with { Models = [] }));
        Assert.Contains("層高", Assert.Throws<UserInputException>(() => SliceJob.Run(request with { Settings = new PrintSettings { LayerHeight = 0 } })).Message);
        Assert.Contains("過大", Assert.Throws<UserInputException>(() => SliceJob.Run(Request(ModelFactory.Cube(20_000)))).Message);
        Assert.Throws<GcodeFormatException>(() => SliceJob.Run(request with { Printer = new PrinterProfile { StartGcode = "M104 S{oops}" } }));
    }

    [Fact]
    public void Weight_UsesFilamentVolumeAndDensity()
    {
        var outcome = SliceJob.Run(Request(ModelFactory.Cube(20), new PrintSettings { InfillDensity = 1 }));
        Assert.Equal(8 * 1.24, outcome.WeightGrams, 0.2);
    }

    [Fact]
    public void SeparateExport_MatchesCombinedRun()
    {
        string a = Path.Combine(Folder, "a.gcode"), b = Path.Combine(Folder, "b.gcode");
        SliceJob.RunAndExport(Request(ModelFactory.Cube(10)), a);
        SliceJob.Export(SliceJob.Run(Request(ModelFactory.Cube(10))), b);
        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(b));
    }
}

public class AtomicFileTests : FolderTest
{
    [Fact]
    public void Success_ReplacesExistingFile()
    {
        string path = Path.Combine(Folder, "a.txt");
        File.WriteAllText(path, "舊");
        AtomicFile.Write(path, s => s.Write("new"u8));
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Folder));
    }

    [Fact]
    public void Failure_KeepsExistingFileAndRemovesTemporary()
    {
        string path = Path.Combine(Folder, "a.txt");
        File.WriteAllText(path, "舊");
        Assert.Throws<IOException>(() => AtomicFile.Write(path, s =>
        {
            s.Write("half"u8);
            throw new IOException("磁碟已滿");
        }));
        Assert.Equal("舊", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Folder));
    }
}

public class ProfileStoreTests : FolderTest
{
    private ProfileStore Store => new(Folder);

    [Fact]
    public void MissingFile_GivesDefaults()
    {
        var result = Store.Load();
        Assert.Null(result.Warning);
        Assert.Equal((220, 220, 250), (result.Library.CurrentPrinter.BedX, result.Library.CurrentPrinter.BedY, result.Library.CurrentPrinter.BedZ));
        Assert.Equal(1.75, result.Library.CurrentMaterial.FilamentDiameter);
        Assert.Empty(result.Library.Validate());
    }

    [Fact]
    public void SavedProfiles_AreRestored()
    {
        var library = new ProfileLibrary
        {
            Printers = [new PrinterProfile { Name = "一號機", BedX = 300, StartGcode = "G28\nG29" }, new PrinterProfile { Name = "二號機" }],
            Settings = new PrintSettings { LayerHeight = 0.15, InfillDensity = 0.35 },
            SelectedPrinter = "二號機",
            SelectedMaterial = "PETG",
        };
        Store.Save(library);
        var loaded = Store.Load().Library;
        Assert.Equal(library.Printers, loaded.Printers);
        Assert.Equal(library.Settings, loaded.Settings);
        Assert.Equal("二號機", loaded.CurrentPrinter.Name);
        Assert.Equal("PETG", loaded.CurrentMaterial.Name);
        Assert.Contains("一號機", File.ReadAllText(Store.FilePath));
    }

    [Theory]
    [InlineData("{ 壞掉的 json")]
    [InlineData("null")]
    [InlineData("{\"version\": 99}")]
    [InlineData("{\"version\": 1, \"printers\": []}")]
    [InlineData("{\"version\": 1, \"printers\": null}")]
    [InlineData("{\"version\": 1, \"settings\": {\"layerHeight\": -1}}")]
    [InlineData("{\"version\": 1, \"printers\": [{\"name\": \"A\"}, {\"name\": \"A\"}]}")]
    public void UnusableFile_FallsBackToDefaultsAndIsBackedUp(string content)
    {
        File.WriteAllText(Store.FilePath, content);
        var result = Store.Load();
        Assert.NotNull(result.Warning);
        Assert.Empty(result.Library.Validate());
        Assert.Equal(content, File.ReadAllText(Path.Combine(Folder, "profiles.invalid-1.json")));
        Store.Save(result.Library);
        Assert.Null(Store.Load().Warning);
        Assert.Equal(content, File.ReadAllText(Path.Combine(Folder, "profiles.invalid-1.json")));
    }

    [Fact]
    public void InvalidLibrary_IsNotSaved()
    {
        Assert.Throws<ArgumentException>(() => Store.Save(new ProfileLibrary { Printers = [new PrinterProfile { Name = "" }] }));
        Assert.False(File.Exists(Store.FilePath));
    }

    [Fact]
    public void DefaultLocation_IsUnderLocalAppData() => Assert.Equal(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LayerSmith", "profiles.json"),
        ProfileStore.CreateDefault().FilePath);
}

[Trait("Category", "Performance")]
public class PerformanceTests
{
    [Fact]
    public void HalfAMillionTriangles_FinishWithinTwentySecondsAndOneAndAHalfGigabytes()
    {
        // 在獨立行程量測，記憶體峰值才不受其他測試影響。
        var start = new ProcessStartInfo("dotnet", ["exec", Path.Combine(AppContext.BaseDirectory, "LayerSmith.Samples.dll"), "benchmark"])
        {
            RedirectStandardOutput = true,
        };
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        TestContext.Current.SendDiagnosticMessage(output);
        TestContext.Current.TestOutputHelper!.WriteLine(output);
        Assert.Contains("layers=500", output);
        Assert.True(Value("seconds") <= 20, output);
        Assert.True(Value("peakMB") <= 1536, output);

        double Value(string name) => double.Parse(Regex.Match(output, name + @"=([\d.]+)").Groups[1].Value, CultureInfo.InvariantCulture);
    }
}
