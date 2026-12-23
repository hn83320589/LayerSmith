using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using LayerSmith.Core.Import;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Samples;

switch (args)
{
    case ["generate", var folder, .. var rest]:
        Generate(folder, includeLarge: rest.Contains("--large"));
        return 0;
    case ["benchmark"]:
        Benchmark();
        return 0;
    default:
        Console.Error.WriteLine("用法：");
        Console.Error.WriteLine("  generate <資料夾> [--large]   產生範例模型、預期結果與兩份 G-code");
        Console.Error.WriteLine("  benchmark                     量測 50 萬面模型從匯入到輸出的時間與記憶體");
        return 1;
}

static void Generate(string folder, bool includeLarge)
{
    Directory.CreateDirectory(folder);
    foreach (var sample in SampleCatalog.All.Where(s => includeLarge || !s.IsLarge))
    {
        File.WriteAllBytes(Path.Combine(folder, sample.FileName), sample.ToFile());
        Console.WriteLine(sample.FileName);
    }

    var options = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };
    var expected = SampleCatalog.All.Select(s => new
    {
        s.FileName, s.Description, s.Unit, s.Layers, s.Volume, s.ShellVolume, s.Areas, s.Repairs, s.Warnings, s.HasSupport, s.CanExport,
    });
    File.WriteAllText(Path.Combine(folder, "expected.json"), JsonSerializer.Serialize(expected, options).ReplaceLineEndings("\n") + "\n");

    foreach (string name in new[] { "cube.stl", "t-cantilever.stl" })
    {
        string output = Path.Combine(folder, Path.ChangeExtension(name, ".gcode"));
        var request = CreateRequest(ModelImporter.Load(Path.Combine(folder, name)));
        SliceJob.RunAndExport(request, output);
        Console.WriteLine(Path.GetFileName(output));
    }
}

static void Benchmark()
{
    string folder = Directory.CreateTempSubdirectory("layersmith-bench-").FullName;
    try
    {
        string model = Path.Combine(folder, "large.stl"), output = Path.Combine(folder, "large.gcode");
        File.WriteAllBytes(model, StlWriter.ToBinary(ModelFactory.Large()));
        GC.Collect(); // 產生模型不計入量測。
        var watch = Stopwatch.StartNew();
        var outcome = SliceJob.RunAndExport(CreateRequest(ModelImporter.Load(model)), output);
        double seconds = watch.Elapsed.TotalSeconds;
        double peak = Process.GetCurrentProcess().PeakWorkingSet64 / 1024.0 / 1024;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"layers={outcome.Layers.Length} seconds={seconds:F2} peakMB={peak:F0} outputMB={new FileInfo(output).Length / 1024.0 / 1024:F1} cpus={Environment.ProcessorCount}"));
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }
}

static SliceRequest CreateRequest(LayerSmith.Core.Geometry.Mesh mesh)
{
    var printer = new PrinterProfile();
    var model = MeshRepairer.Repair(mesh);
    var placed = model with { Mesh = new ModelPlacement(printer.BedX / 2, printer.BedY / 2).Apply(model.Mesh) };
    return new SliceRequest([placed], new PrintSettings(), printer, new MaterialProfile());
}
