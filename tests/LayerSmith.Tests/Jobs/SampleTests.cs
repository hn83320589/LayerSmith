using LayerSmith.Core.Import;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Reference;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Jobs;

public class SampleTests
{
    public static TheoryData<string> Names => [.. SampleCatalog.All.Select(s => s.FileName)];

    [Theory]
    [MemberData(nameof(Names))]
    public void Sample_MatchesItsExpectedResult(string name)
    {
        var sample = SampleCatalog.All.Single(s => s.FileName == name);
        byte[] file = sample.ToFile();
        var mesh = name.EndsWith(".obj", StringComparison.Ordinal) ? ObjReader.Read(file, sample.Unit) : StlReader.Read(file, sample.Unit);
        var model = MeshRepairer.Repair(mesh);
        var placed = model with { Mesh = new ModelPlacement(110, 110).Apply(model.Mesh) };
        var outcome = SliceJob.Run(new SliceRequest([placed], new PrintSettings(), new PrinterProfile(), new MaterialProfile()));

        Assert.Equal(sample.Layers, outcome.Layers.Length);
        Assert.Equal(sample.Repairs, model.Report.Issues.Where(i => i.Kind != IssueKind.DuplicateVertices)
            .Select(i => new ExpectedIssue(i.Kind, i.Status, i.Count)));
        Assert.Equal(sample.Warnings.Select(w => (w.Kind, w.FirstLayer, w.LastLayer)),
            outcome.Issues.Select(i => (i.Kind, i.Layers[0].Layer, i.Layers[^1].Layer)));
        foreach (var (expected, actual) in sample.Warnings.Zip(outcome.Issues))
        {
            if (expected.MaxValue is { } value)
            {
                MeshExtensions.AssertRelative(value, actual.Layers.Max(l => l.Value), 0.05);
            }
        }

        Assert.Equal(sample.CanExport, outcome.ExportError is null);
        Assert.Equal(sample.HasSupport, outcome.Toolpaths.Any(t => !t.Support.IsEmpty));
        foreach (var area in sample.Areas)
        {
            MeshExtensions.AssertRelative(area.AreaMm2, outcome.Toolpaths[area.Layer].Contours.AreaMm2, 1e-5);
        }

        if (sample.CanExport)
        {
            MeshExtensions.AssertRelative(sample.ShellVolume ?? sample.Volume, model.Volume, 1e-5);
            MeshExtensions.AssertRelative(sample.ShellVolume ?? sample.Volume, ReferenceGeometry.Volume(model.Mesh.ToSoup()), 1e-5);
            double layered = outcome.Toolpaths.Sum(t => t.Contours.AreaMm2 * outcome.Layers[t.Layer].Height);
            MeshExtensions.AssertRelative(sample.Volume, layered, 0.05); // 每個水平面最多差半層。
        }
    }

    [Fact]
    public void Catalog_CoversTheRequiredModels() => Assert.True(SampleCatalog.All.Count >= 12);
}
