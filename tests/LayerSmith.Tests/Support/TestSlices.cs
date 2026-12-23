using LayerSmith.Core.Geometry;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Slicing;
using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Tests.Support;

public static class TestSlices
{
    public static (LayerInfo[] Layers, SliceResult[] Slices, LayerToolpaths[] Paths) Generate(Mesh mesh, PrintSettings settings)
    {
        var model = MeshRepairer.Repair(mesh);
        var layers = LayerSchedule.Create(mesh.ComputeBounds().Max.Z, settings.FirstLayerHeight, settings.LayerHeight);
        var slices = Slicer.Slice([model], layers);
        return (layers, slices, ToolpathGenerator.Generate(slices, settings));
    }

    /// <summary>把同一個輪廓重複成多層，用於只關心單層結果的測試。</summary>
    public static LayerToolpaths[] Stack(Region region, int count, PrintSettings settings) =>
        ToolpathGenerator.Generate(Enumerable.Repeat(new SliceResult(region, [], []), count).ToArray(), settings);
}
