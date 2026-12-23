using LayerSmith.Core.Gcode;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;
using LayerSmith.Core.Timing;
using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Tests.Support;

/// <summary>測試用的完整切片流程。</summary>
public sealed record TestPrint(
    LayerInfo[] Layers, LayerToolpaths[] Toolpaths, PrintPlan Plan, PrintSettings Settings, PrinterProfile Printer, MaterialProfile Material)
{
    public static TestPrint Create(
        Mesh mesh, PrintSettings? settings = null, PrinterProfile? printer = null, MaterialProfile? material = null, bool optimize = true)
    {
        settings ??= new PrintSettings();
        printer ??= new PrinterProfile();
        material ??= new MaterialProfile();
        var (layers, _, paths) = TestSlices.Generate(mesh, settings);
        return new TestPrint(layers, paths, PrintPlanner.Create(layers, paths, settings, printer, material, optimize), settings, printer, material);
    }

    /// <summary>隨機模型與隨機設定；層高偏大以縮短測試時間。</summary>
    public static TestPrint Random(Random random)
    {
        var settings = new PrintSettings
        {
            FirstLayerHeight = random.Range(0.3, 0.8), LayerHeight = random.Range(0.4, 1), LineWidth = random.Range(0.3, 0.8),
            WallCount = random.Next(1, 4), InfillDensity = random.Range(0, 0.6), TopLayers = random.Next(4), BottomLayers = random.Next(4),
            SeamAngle = random.Range(0, 360), OuterWallSpeed = random.Range(10, 120), InfillSpeed = random.Range(10, 200),
        };
        var printer = new PrinterProfile
        {
            RetractLength = random.Range(0.1, 6), RetractMinTravel = random.Range(0, 4), Acceleration = random.Range(200, 5000), TravelSpeed = random.Range(50, 300),
        };
        var material = new MaterialProfile { FilamentDiameter = random.Next(2) == 0 ? 1.75 : 2.85, Flow = random.Range(0.8, 1.2) };
        return Create(RandomShapes.Solid(random), settings, printer, material);
    }

    public string ToGcode()
    {
        var text = new StringWriter();
        GcodeWriter.Write(text, Plan, Printer, Material, TimeEstimator.Estimate(Plan));
        return text.ToString();
    }

    public double FilamentPerMm(int layer) =>
        Settings.LineWidth * Layers[layer].Height / (Math.PI * Material.FilamentDiameter * Material.FilamentDiameter / 4) * Material.Flow;
}
