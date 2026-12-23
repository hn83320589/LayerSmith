using LayerSmith.Core.Geometry;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Toolpaths;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Planning;

public class PathOrderTests
{
    /// <summary>與方向、起點無關的路徑指紋。</summary>
    private static string Fingerprint(PlannedPath path)
    {
        var edges = path.Points.Zip(path.Points.Skip(1), (a, b) => (a.X, a.Y).CompareTo((b.X, b.Y)) <= 0 ? $"{a}{b}" : $"{b}{a}");
        return path.Kind + string.Concat(edges.Order());
    }

    [Fact]
    public void EveryPathIsPrintedOnce_AndTravelNeverGrows() => Property.Check(1401, 60, random =>
    {
        var settings = new PrintSettings { LayerHeight = 0.6, FirstLayerHeight = 0.6, InfillDensity = random.Range(0, 1), WallCount = random.Next(1, 4) };
        var mesh = random.Next(3) == 0 ? ModelFactory.Islands() : RandomShapes.Solid(random);
        var optimized = TestPrint.Create(mesh, settings).Plan;
        var baseline = TestPrint.Create(mesh, settings, optimize: false).Plan;
        Assert.True(optimized.TravelMm <= baseline.TravelMm + 1e-9, $"{optimized.TravelMm} > {baseline.TravelMm}");
        for (int i = 0; i < baseline.Layers.Count; i++)
        {
            Assert.Equal(baseline.Layers[i].Paths.Select(Fingerprint).Order(), optimized.Layers[i].Paths.Select(Fingerprint).Order());
        }
    });

    [Fact]
    public void Islands_TravelIsClearlyReduced()
    {
        double optimized = TestPrint.Create(ModelFactory.Islands()).Plan.TravelMm;
        double baseline = TestPrint.Create(ModelFactory.Islands(), optimize: false).Plan.TravelMm;
        Assert.True(optimized < baseline * 0.8, $"{optimized} / {baseline}");
    }

    [Fact]
    public void Walls_ArePrintedBeforeFill_InEachIsland()
    {
        foreach (var layer in TestPrint.Create(ModelFactory.Cube(20)).Plan.Layers)
        {
            var kinds = layer.Paths.Select(p => p.Kind).ToList();
            Assert.Equal(PathKind.InnerWall, kinds[0]);
            Assert.Equal(PathKind.OuterWall, kinds[1]);
            Assert.All(kinds.Skip(2), k => Assert.True(k is PathKind.Solid or PathKind.Infill));
        }
    }

    [Theory]
    [InlineData(90, 20, 20)] // 朝 Y 最大；同高時取右側
    [InlineData(0, 20, 0)]
    [InlineData(180, 0, 20)]
    [InlineData(270, 0, 0)]
    [InlineData(45, 20, 20)]
    public void Seam_IsPlacedTowardTheChosenDirection(double angle, double cornerX, double cornerY)
    {
        var settings = new PrintSettings { SeamAngle = angle };
        double half = settings.LineWidth / 2;
        foreach (var layer in TestPrint.Create(ModelFactory.Cube(20), settings).Plan.Layers)
        {
            var start = layer.Paths.Single(p => p.Kind == PathKind.OuterWall).Points[0];
            Assert.Equal(cornerX == 0 ? half : 20 - half, start.XMm, 3);
            Assert.Equal(cornerY == 0 ? half : 20 - half, start.YMm, 3);
        }
    }

    [Fact]
    public void Seam_IsTheFarthestVertex_OnCurvedShapes()
    {
        var plan = TestPrint.Create(ModelFactory.Sphere(10)).Plan;
        Assert.All(plan.Layers.SelectMany(l => l.Paths).Where(p => p.IsClosed), p => Assert.Equal(p.Points.Max(q => q.Y), p.Points[0].Y));
    }

    [Fact]
    public void Plan_UsesNozzleHeightAtLayerTop()
    {
        var plan = TestPrint.Create(ModelFactory.Cube(20)).Plan;
        Assert.Equal(99, plan.Layers.Count);
        Assert.Equal([300, 500, 700], plan.Layers.Take(3).Select(l => l.Z));
    }
}

public class RetractionTests
{
    private static readonly Region TwoIslands = Region.Rectangle(0, 0, 10, 10).Union(Region.Rectangle(12, 0, 22, 10));

    [Theory]
    [InlineData(5, 5, 15, 5, true)]
    [InlineData(1, 1, 9, 9, false)] // 全程在輪廓內
    [InlineData(10.5, 5, 11.5, 5, false)] // 全程在輪廓外
    [InlineData(-5, -5, 30, -5, false)]
    [InlineData(5, 5, 11, 5, true)]
    [InlineData(-5, 15, 25, 15, false)]
    public void Crossing_DetectsContourBoundaries(double x0, double y0, double x1, double y1, bool expected) =>
        Assert.Equal(expected, PrintPlanner.Crosses(TwoIslands, Point(x0, y0), Point(x1, y1)));

    [Fact]
    public void Crossing_ThroughAVertex_IsDetected() =>
        Assert.True(PrintPlanner.Crosses(TwoIslands, Point(5, 5), Point(15, 15)));

    [Fact]
    public void Crossing_LeavingThroughAHole_IsDetected()
    {
        var ring = Region.Rectangle(0, 0, 20, 20).Subtract(Region.Rectangle(5, 5, 15, 15));
        Assert.True(PrintPlanner.Crosses(ring, Point(2, 10), Point(18, 10)));
        Assert.False(PrintPlanner.Crosses(ring, Point(2, 2), Point(18, 2)));
    }

    [Theory]
    [InlineData(1.4, false)]
    [InlineData(1.5, false)]
    [InlineData(1.501, true)]
    [InlineData(3, true)]
    public void Retraction_RequiresTravelLongerThanTheLimit(double travel, bool expected)
    {
        // 兩條外牆相距固定的空移長度，中間隔著輪廓邊界。
        double gap = travel - 0.6; // 兩個接縫位於各自的同一角，距離為模型寬 0.6 加上間隔。
        var mesh = ModelFactory.Combine(ModelFactory.Box(default, new(0.6, 5, 0.3)), ModelFactory.Box(new(0.6 + gap, 0, 0), new(1.2 + gap, 5, 0.3)));
        var settings = new PrintSettings { WallCount = 1, SeamAngle = 90, InfillDensity = 0, TopLayers = 0, BottomLayers = 0 };
        var paths = TestPrint.Create(mesh, settings).Plan.Layers[0].Paths;
        Assert.Equal(2, paths.Count);
        Assert.Equal(travel, paths[0].Points[^1].DistanceTo(paths[1].Points[0]), 3);
        Assert.Equal(expected, paths[1].RetractBefore);
    }

    [Fact]
    public void ZeroRetractLength_DisablesRetraction() => Assert.DoesNotContain(
        TestPrint.Create(ModelFactory.Islands(), printer: new PrinterProfile { RetractLength = 0 }).Plan.Layers.SelectMany(l => l.Paths), p => p.RetractBefore);

    [Fact]
    public void Decision_MatchesTheRuleEverywhere() => Property.Check(1501, 30, random =>
    {
        var print = TestPrint.Random(random);
        var position = default(GridPoint);
        for (int i = 0; i < print.Plan.Layers.Count; i++)
        {
            foreach (var path in print.Plan.Layers[i].Paths)
            {
                // 以密集取樣判斷是否跨越邊界，與正式的線段相交判斷互相獨立。
                double length = position.DistanceTo(path.Points[0]);
                bool firstInside = Inside(0), changed = false;
                for (int s = 1; s <= 200 && !changed; s++)
                {
                    changed = Inside(s / 200.0) != firstInside;
                }

                if (changed && length > print.Printer.RetractMinTravel)
                {
                    Assert.True(path.RetractBefore, "跨越輪廓的長空移沒有回抽");
                }

                if (length <= print.Printer.RetractMinTravel)
                {
                    Assert.False(path.RetractBefore, "短空移不應回抽");
                }

                position = path.Points[^1];

                bool Inside(double t) => PlaneGeometry.Contains(print.Toolpaths[i].Contours,
                    position.XMm + t * (path.Points[0].XMm - position.XMm), position.YMm + t * (path.Points[0].YMm - position.YMm));
            }
        }
    });

    private static GridPoint Point(double x, double y) => new((int)Math.Round(x * 1000), (int)Math.Round(y * 1000));
}
