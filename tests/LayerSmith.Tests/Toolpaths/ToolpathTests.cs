using LayerSmith.Core.Geometry;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Toolpaths;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Toolpaths;

public class RegionTests
{
    private static readonly Region Square = Region.Rectangle(0, 0, 10, 10);

    [Fact]
    public void BooleanOperations_GiveExactAreas()
    {
        var other = Region.Rectangle(5, 5, 15, 15);
        Assert.Equal(175, Square.Union(other).AreaMm2, 9);
        Assert.Equal(25, Square.Intersect(other).AreaMm2, 9);
        Assert.Equal(75, Square.Subtract(other).AreaMm2, 9);
    }

    [Fact]
    public void EmptyOperands_AreHandled()
    {
        Assert.Same(Square, Square.Union(Region.Empty));
        Assert.Same(Square, Region.Empty.Union(Square));
        Assert.True(Square.Intersect(Region.Empty).IsEmpty);
        Assert.True(Region.Empty.Subtract(Square).IsEmpty);
        Assert.True(Region.Empty.Offset(1).IsEmpty);
        Assert.Empty(Region.Empty.Split());
    }

    [Theory]
    [InlineData(1, 144)]
    [InlineData(-1, 64)]
    [InlineData(-5, 0)]
    public void Offset_KeepsRightAngles(double distance, double area) => Assert.Equal(area, Square.Offset(distance).AreaMm2, 9);

    [Fact]
    public void Split_KeepsHolesWithTheirOwner()
    {
        var region = Square.Subtract(Region.Rectangle(2, 2, 8, 8)).Union(Region.Rectangle(4, 4, 6, 6)).Union(Region.Rectangle(20, 0, 21, 1));
        Assert.Equal([1.0, 4.0, 64.0], region.Split().Select(p => Math.Round(p.AreaMm2, 6)).Order());
    }
}

public class WallTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void WallCount_IsRespected(int count)
    {
        var layer = TestSlices.Stack(Region.Rectangle(0, 0, 20, 20), 1, new PrintSettings { WallCount = count })[0];
        Assert.Single(layer.Paths, p => p.Kind == PathKind.OuterWall);
        Assert.Equal(count - 1, layer.Paths.Count(p => p.Kind == PathKind.InnerWall));
    }

    [Fact]
    public void HolesAndIslands_GetTheirOwnWalls()
    {
        var region = Region.Rectangle(0, 0, 30, 30).Subtract(Region.Rectangle(10, 10, 20, 20)).Union(Region.Rectangle(40, 0, 50, 10));
        var walls = TestSlices.Stack(region, 1, new PrintSettings())[0].Paths.Where(p => p.Kind == PathKind.OuterWall).ToArray();
        Assert.Equal(3, walls.Length);
        Assert.Equal(2, walls.Select(w => w.Group).Distinct().Count());
        Assert.All(walls, w => Assert.True(w.IsClosed));
    }

    [Fact]
    public void ZeroWalls_AreRejectedBySettings() =>
        Assert.Contains("外牆圈數", Assert.Single(new PrintSettings { WallCount = 0 }.Validate()));

    [Fact]
    public void Walls_KeepTheConfiguredDistance() => Property.Check(901, 80, random =>
    {
        var region = PlaneGeometry.RandomRegion(random);
        var settings = new PrintSettings { LineWidth = random.Range(0.3, 0.8), WallCount = random.Next(1, 4) };
        foreach (var path in TestSlices.Stack(region, 1, settings)[0].Paths.Where(p => p.IsClosed))
        {
            // 由面積分類圈數不可靠，改以取樣點中最小的距離判斷屬於哪一圈。
            var samples = PlaneGeometry.Sample(path.Points, true, 7).Select(p => (p, Hit: PlaneGeometry.DistanceTo(region, p.X, p.Y))).ToArray();
            int ring = (int)Math.Round(samples.Min(s => s.Hit.Distance) / settings.LineWidth - 0.5);
            Assert.Equal(path.Kind == PathKind.OuterWall, ring == 0);
            double expected = (ring + 0.5) * settings.LineWidth;
            foreach (var (point, hit) in samples)
            {
                Assert.True(PlaneGeometry.Contains(region, point.X, point.Y), $"外牆超出輪廓：{point}");
                Assert.True(hit.Distance >= expected - 0.005, $"距離 {hit.Distance} 小於設定值 {expected}");
                Assert.True(!hit.OnEdgeInterior || hit.Distance <= expected + 0.005, $"距離 {hit.Distance} 大於設定值 {expected}");
            }
        }
    });
}

public class FillTests
{
    [Fact]
    public void Fill_StaysInsideTheContour() => Property.Check(902, 80, random =>
    {
        var region = PlaneGeometry.RandomRegion(random);
        var settings = new PrintSettings
        {
            LineWidth = random.Range(0.3, 0.8), WallCount = random.Next(1, 4), InfillDensity = random.Range(0.1, 1), TopLayers = 0, BottomLayers = random.Next(2),
        };
        double margin = (settings.WallCount - 0.15) * settings.LineWidth;
        foreach (var path in TestSlices.Stack(region, 2, settings)[random.Next(2)].Paths.Where(p => !p.IsClosed))
        {
            foreach (var (x, y) in PlaneGeometry.Sample(path.Points, false, 5))
            {
                Assert.True(PlaneGeometry.Contains(region, x, y), "填充超出輪廓");
                double distance = PlaneGeometry.DistanceTo(region, x, y).Distance;
                Assert.True(distance >= margin - 0.005, $"填充中心線距離 {distance}，應至少 {margin}");
                Assert.True(distance >= settings.LineWidth / 2 - 0.01, "線的邊緣超出輪廓 0.01 mm 以上");
            }
        }
    });

    [Fact]
    public void Density_MatchesMaterialRatio() => Property.Check(1101, 120, random =>
    {
        double width = random.Range(0.35, 0.7), density = random.Range(0.1, 1), x = random.Range(0, 50), y = random.Range(0, 50);
        var region = random.Next(2) == 0
            ? Region.Rectangle(x, y, x + random.Range(60, 150), y + random.Range(60, 150))
            : Region.FromPolygon(Enumerable.Range(0, 60).Select(i => (120 + 60 * Math.Cos(i * Math.PI / 30), 120 + 60 * Math.Sin(i * Math.PI / 30))).ToArray());
        var settings = new PrintSettings { LineWidth = width, InfillDensity = density, TopLayers = 0, BottomLayers = 0 };
        var layer = TestSlices.Stack(region, 1, settings)[0];
        double length = layer.Paths.Where(p => p.Kind == PathKind.Infill).Sum(p => PlaneGeometry.LengthMm(p.Points, false));
        double ratio = length * width / layer.Sparse.AreaMm2;
        Assert.True(Math.Abs(ratio - density) <= 0.02, $"設定 {density:P1}，實際 {ratio:P1}");
    });

    [Fact]
    public void InfillLines_AlignToTheBedOriginOnEveryLayer() => Property.Check(1102, 60, random =>
    {
        double density = random.Range(0.1, 1);
        var settings = new PrintSettings { InfillDensity = density, TopLayers = 0, BottomLayers = 0 };
        double spacing = settings.LineWidth / density;
        for (int layer = 0; layer < 4; layer++)
        {
            // 每層輪廓不同，線仍必須落在同一組位置上。
            var region = PlaneGeometry.RandomRegion(random);
            foreach (var path in TestSlices.Stack(region, 4, settings)[layer].Paths.Where(p => p.Kind == PathKind.Infill))
            {
                foreach (var p in path.Points)
                {
                    double across = (layer % 2 == 0 ? p.Y - p.X : p.X + p.Y) / Math.Sqrt(2) / Region.UnitsPerMm / spacing;
                    Assert.True(Math.Abs(across - Math.Round(across)) * spacing < 1e-5, $"第 {layer} 層的線偏離格線");
                }
            }
        }
    });

    [Fact]
    public void ZeroDensity_ProducesNoInfill()
    {
        var layers = TestSlices.Stack(Region.Rectangle(0, 0, 20, 20), 20, new PrintSettings { InfillDensity = 0 });
        Assert.DoesNotContain(layers.SelectMany(l => l.Paths), p => p.Kind == PathKind.Infill);
        Assert.Contains(layers[0].Paths, p => p.Kind == PathKind.Solid);
    }

    [Fact]
    public void LineThroughVertices_ProducesPairedHits()
    {
        // 菱形的頂點恰好落在線上。
        var diamond = Region.FromPolygon((0, -2), (2, 0), (0, 2), (-2, 0));
        var lines = LineFiller.Fill(diamond, 1, 0);
        Assert.Equal(3, lines.Count);
        Assert.Equal(8, lines.Sum(l => Region.ToMm(Math.Abs(l.To.X - l.From.X))), 9);
    }

    [Fact]
    public void Fill_SkipsHoles()
    {
        var region = Region.Rectangle(0, 0, 10, 10).Subtract(Region.Rectangle(3, 3, 7, 7));
        double length = LineFiller.Fill(region, 0.1, 0).Sum(l => Region.ToMm(l.To.X - l.From.X));
        Assert.Equal(84, length * 0.1, 0.5);
    }
}

public class SolidRegionTests
{
    // 首層與層高相同，讓每層的高度容易推算；填充區域內縮 1.85 × 0.45 = 0.8325。
    private static readonly PrintSettings Settings = new() { FirstLayerHeight = 0.2, SupportEnabled = false };
    private const double Inset = 0.8325;

    [Fact]
    public void Cube_IsSolidOnlyAtTopAndBottom()
    {
        var layers = TestSlices.Generate(ModelFactory.Cube(20), Settings).Paths;
        Assert.Equal(100, layers.Length);
        for (int i = 0; i < layers.Length; i++)
        {
            bool solid = i < 4 || i >= 96;
            double full = Math.Pow(20 - 2 * Inset, 2);
            Assert.Equal(solid ? full : 0, layers[i].Solid.AreaMm2, 6);
            Assert.Equal(solid ? 0 : full, layers[i].Sparse.AreaMm2, 6);
        }
    }

    [Theory]
    [InlineData(20, 0)] // 踏面下方第 5 層：看不到踏面
    [InlineData(21, 10 - Inset)]
    [InlineData(24, 10 - Inset)]
    [InlineData(25, 0)] // 已進入上一階
    public void Stairs_AreSolidBelowEachTread(int layer, double solidWidth)
    {
        // 第一個踏面在 z = 5（第 24 層頂），露出 x = 30 到 40。
        var layers = TestSlices.Generate(ModelFactory.Stairs(), Settings).Paths;
        Assert.Equal(solidWidth * (20 - 2 * Inset), layers[layer].Solid.AreaMm2, 6);
    }

    [Theory]
    [InlineData(99, 0)]
    [InlineData(100, 30 - 2 * Inset)] // 平台底面：左右兩側懸空處為實心
    [InlineData(103, 30 - 2 * Inset)]
    [InlineData(104, 0)]
    [InlineData(121, 40 - 2 * Inset)] // 頂面
    public void PlatformAppearingMidway_IsSolidAtItsUnderside(int layer, double solidWidth)
    {
        // T 形：z = 20 出現寬 40 的平台，中柱寬 10。中柱頂端 4 層因上方仍有平台而不必實心。
        var layers = TestSlices.Generate(ModelFactory.TCantilever(), Settings).Paths;
        Assert.Equal(solidWidth * (15 - 2 * Inset), layers[layer].Solid.AreaMm2, 6);
    }

    [Fact]
    public void Slope_IsSolidWhereRecentLayersAreMissing()
    {
        // 60° 斜面每層前進 0.2·tan60°；往下第 4 層的輪廓短了 4 倍。
        var layers = TestSlices.Generate(ModelFactory.Overhang(60), Settings).Paths;
        double width = 4 * 0.2 * Math.Tan(Math.PI / 3) - Inset;
        Assert.Equal(width * (20 - 2 * Inset), layers[30].Solid.AreaMm2, 4);
        Assert.Equal(0, TestSlices.Generate(ModelFactory.Overhang(45), Settings).Paths[30].Solid.AreaMm2, 4);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 0, 2)]
    [InlineData(0, 3, 3)]
    [InlineData(1, 1, 2)]
    public void LayerCounts_AreIndependentlyConfigurable(int top, int bottom, int solidLayers)
    {
        var layers = TestSlices.Stack(Region.Rectangle(0, 0, 20, 20), 30, Settings with { TopLayers = top, BottomLayers = bottom });
        Assert.Equal(solidLayers, layers.Count(l => !l.Solid.IsEmpty));
    }

    [Fact]
    public void ModelThinnerThanSolidLayers_IsFullySolid() =>
        Assert.All(TestSlices.Stack(Region.Rectangle(0, 0, 20, 20), 6, Settings), l => Assert.True(l.Sparse.IsEmpty));
}

public class ThinAreaTests
{
    [Theory]
    [InlineData(0.2, true)]
    [InlineData(0.3, true)]
    [InlineData(0.44, true)]
    [InlineData(0.46, false)]
    [InlineData(1, false)]
    public void Walls_NarrowerThanTheLine_AreReported(double thickness, bool reported)
    {
        var thin = ToolpathGenerator.FindThinAreas(Region.Rectangle(0, 0, 20, thickness), 7, 0.45);
        Assert.Equal(reported, thin is not null);
        if (thin is not null)
        {
            Assert.Equal(7, thin.Layer);
            Assert.False(thin.OnlySharpCorners);
            MeshExtensions.AssertRelative(20 * thickness, thin.AreaMm2, 0.05);
        }
    }

    [Fact]
    public void ThinFinOnThickBody_ReportsOnlyTheFin()
    {
        var region = Region.Rectangle(0, 0, 10, 10).Union(Region.Rectangle(9, 4, 25, 4.3));
        MeshExtensions.AssertRelative(15 * 0.3, ToolpathGenerator.FindThinAreas(region, 0, 0.45)!.AreaMm2, 0.05);
    }

    [Fact]
    public void ThinWallSample_ListsEveryAffectedLayer()
    {
        var (layers, _, paths) = TestSlices.Generate(ModelFactory.ThinWall(), new PrintSettings());
        var thin = paths.Where(p => p.Thin is not null).ToArray();
        Assert.Equal(layers.Where(l => l.Middle > 2).Select(l => l.Index), thin.Select(t => t.Layer));
        Assert.All(thin, t => MeshExtensions.AssertRelative(6, t.Thin!.AreaMm2, 0.05));
    }

    [Fact]
    public void SharpTip_IsLabelledAsCorner()
    {
        var thin = ToolpathGenerator.FindThinAreas(Region.FromPolygon((0, 0), (20, -4), (20, 4)), 0, 0.45);
        Assert.True(thin!.OnlySharpCorners);
    }

    [Fact]
    public void RoundAndSquareShapes_AreNotReported()
    {
        Assert.Null(ToolpathGenerator.FindThinAreas(Region.Rectangle(0, 0, 5, 5), 0, 0.45));
        var circle = Region.FromPolygon(Enumerable.Range(0, 200).Select(i => (5 * Math.Cos(i * Math.PI / 100), 5 * Math.Sin(i * Math.PI / 100))).ToArray());
        Assert.Null(ToolpathGenerator.FindThinAreas(circle, 0, 0.45));
    }
}

public class SupportTests
{
    private static readonly PrintSettings Settings = new() { FirstLayerHeight = 0.2 };

    [Fact]
    public void TCantilever_IsSupportedUnderBothArms()
    {
        // 平台底面在第 100 層；支撐到第 98 層為止，與中柱保持 0.8 mm。
        var layers = TestSlices.Generate(ModelFactory.TCantilever(), Settings).Paths;
        double armsBesideColumn = 2 * (15 - 0.8) * 15;
        Assert.All(layers[..99], l => Assert.Equal(armsBesideColumn, l.Support.AreaMm2, 6));
        Assert.All(layers[99..], l => Assert.True(l.Support.IsEmpty));
        Assert.All(layers[..99], l => Assert.Contains(l.Paths, p => p.Kind == PathKind.Support && p.Group == ToolpathGenerator.SupportGroup));
    }

    [Fact]
    public void Overhang_FollowsTheFormula()
    {
        // 下層往外偏移 h·tan45° = 0.2 之後，剩下的才是懸空區域。
        var area = SupportGenerator.Overhang(Region.Rectangle(0, 0, 40, 15), Region.Rectangle(15, 0, 25, 15), Settings).AreaMm2;
        Assert.Equal(2 * (15 - 0.2) * 15, area, 6);
    }

    [Theory]
    [InlineData(1.19, false)] // 剩餘寬 0.99，長 1：不足 1 mm²
    [InlineData(1.21, true)]
    public void SmallOverhangs_AreIgnored(double reach, bool expected)
    {
        var below = Region.Rectangle(0, 0, 10, 1);
        var slices = new[] { below, below, below, Region.Rectangle(0, 0, 10 + reach, 1) }
            .Select(r => new LayerSmith.Core.Slicing.SliceResult(r, [], [])).ToArray();
        var layers = ToolpathGenerator.Generate(slices, Settings);
        Assert.Equal(expected, !layers[1].Support.IsEmpty);
        Assert.Equal(expected ? 0 : reach - 0.2, layers[3].Ignored?.AreaMm2 ?? 0, 6);
    }

    [Fact]
    public void Support_StopsAtModelSurface()
    {
        // 底座上方懸空的平台：支撐只到底座頂面，底座下方與內部沒有支撐。
        var mesh = ModelFactory.Combine(
            ModelFactory.Box(new(0, 0, 0), new(30, 20, 4)), ModelFactory.Box(new(0, 0, 3), new(5, 20, 14)), ModelFactory.Box(new(0, 0, 13), new(30, 20, 16)));
        var layers = TestSlices.Generate(mesh, Settings).Paths;
        Assert.All(layers[..20], l => Assert.True(l.Support.IsEmpty));
        Assert.All(layers[20..64], l => Assert.Equal((25 - 0.8) * 20, l.Support.AreaMm2, 6));
        Assert.All(layers[64..], l => Assert.True(l.Support.IsEmpty));
    }

    [Fact]
    public void Support_CanBeDisabled() => Assert.All(
        TestSlices.Generate(ModelFactory.TCantilever(), Settings with { SupportEnabled = false }).Paths, l => Assert.True(l.Support.IsEmpty));

    [Theory]
    [InlineData(45, 0.3, false)]
    [InlineData(45, 0.2, false)]
    [InlineData(30, 0.3, false)]
    [InlineData(60, 0.3, true)]
    public void Slopes_AreSupportedOnlyBeyondTheAngle(double degrees, double firstLayer, bool expected)
    {
        var layers = TestSlices.Generate(ModelFactory.Overhang(degrees), new PrintSettings { FirstLayerHeight = firstLayer }).Paths;
        Assert.Equal(expected, layers.Any(l => !l.Support.IsEmpty));
    }

    [Fact]
    public void SlopeSupport_IsContinuousAndHasLines()
    {
        // 60° 斜面，高 15：頂端外伸 25.98。底層的支撐應是一整片，而非每層一條細帶。
        var layers = TestSlices.Generate(ModelFactory.Overhang(60), Settings).Paths;
        double reach = 15 * Math.Tan(Math.PI / 3), step = 0.2 * Math.Tan(Math.PI / 3);
        var bottom = layers[0];
        Assert.Single(bottom.Support.Rings);
        double width = reach - step / 2 - step / 2 - 0.8; // 頂層切面到底層切面，再扣 0.8。
        Assert.Equal(width * 20, bottom.Support.AreaMm2, 1);
        double length = bottom.Paths.Where(p => p.Kind == PathKind.Support).Sum(p => PlaneGeometry.LengthMm(p.Points, false));
        Assert.Equal(7 * (width - 0.45), length, 1); // 線距 2.5 mm、寬 20 mm：y = 2.5 … 17.5 共 7 條。
    }

    [Theory]
    [InlineData(60, 0.2)]
    [InlineData(60, 0.1)]
    [InlineData(60, 0.05)]
    [InlineData(50, 0.1)]
    public void SlopeSupport_DoesNotDependOnLayerHeight(double degrees, double layerHeight)
    {
        // 寬 10 mm 的斜面：層高越小，每層懸空越窄，單層可能不到 1 mm²，但整片斜面仍然需要支撐。
        double reach = 15 * Math.Tan(degrees * Math.PI / 180);
        var mesh = ModelFactory.Prism([(0, 0), (15, 0), (15 + reach, 15), (0, 15)], 0, 10);
        var layers = TestSlices.Generate(mesh, new PrintSettings { FirstLayerHeight = layerHeight, LayerHeight = layerHeight }).Paths;
        Assert.Equal((reach - 0.8) * 10, layers[0].Support.AreaMm2, tolerance: 6);
        Assert.Contains(layers[0].Paths, p => p.Kind == PathKind.Support);
        Assert.All(layers, l => Assert.Null(l.Ignored));
    }

    [Theory]
    [InlineData(3, 0.27)] // 每層 0.3 × 0.3 mm，共 3 層：合計不足 1 mm²
    [InlineData(20, 0)] // 每層一樣小，但連續 20 層
    public void SmallOverhangs_AreJudgedByTheirTotalAndNeverSilent(int steps, double ignored)
    {
        // 直柱旁伸出一道窄階梯，每層往外多 0.5 mm；扣掉 h·tan 45° 後每層懸空 0.3 mm。
        var slices = Enumerable.Range(0, 30 + steps).Select(i =>
        {
            var body = Region.Rectangle(0, 0, 10, 10);
            int k = i - 9;
            return new LayerSmith.Core.Slicing.SliceResult(k <= 0 ? body : body.Union(Region.Rectangle(9, 4, 10 + 0.5 * Math.Min(k, steps), 4.3)), [], []);
        }).ToArray();
        var layers = ToolpathGenerator.Generate(slices, Settings);
        Assert.Equal(ignored, layers.Sum(l => l.Ignored?.AreaMm2 ?? 0), 6);
        Assert.Equal(ignored == 0, layers.Any(l => !l.Support.IsEmpty));
    }

    [Fact]
    public void TinySupportArea_IsReported()
    {
        // 支撐區域 2 × 0.6 mm，內縮後沒有線通過（線距 2.5 mm，位置避開 0）。
        var below = Region.Rectangle(0, 0, 10, 1.6);
        var above = below.Union(Region.Rectangle(11, 1, 14, 1.6));
        var slices = new[] { below, below, below, above }.Select(r => new LayerSmith.Core.Slicing.SliceResult(r, [], [])).ToArray();
        var layers = ToolpathGenerator.Generate(slices, Settings);
        Assert.Equal(3 * 0.6, layers[1].Unsupported!.AreaMm2, 6);
        Assert.Null(layers[2].Unsupported);
    }

    [Fact]
    public void NarrowTopOfASlopeSupport_IsNotReported() => Assert.All(
        TestSlices.Generate(ModelFactory.Overhang(60), new PrintSettings()).Paths, l => Assert.Null(l.Unsupported));

    [Fact]
    public void SupportLines_KeepTheGapIncludingTheirWidth() => Property.Check(1301, 40, random =>
    {
        var mesh = RandomShapes.Solid(random);
        var settings = new PrintSettings { LayerHeight = 0.4, FirstLayerHeight = 0.4, SupportGap = random.Range(0.3, 1.5) };
        foreach (var layer in TestSlices.Generate(mesh, settings).Paths)
        {
            foreach (var path in layer.Paths.Where(p => p.Kind == PathKind.Support))
            {
                foreach (var (x, y) in PlaneGeometry.Sample(path.Points, false, 8))
                {
                    Assert.False(PlaneGeometry.Contains(layer.Contours, x, y), "支撐穿過模型");
                    double gap = PlaneGeometry.DistanceTo(layer.Contours, x, y).Distance - settings.LineWidth / 2;
                    Assert.True(gap >= settings.SupportGap - 1e-4, $"第 {layer.Layer} 層間距 {gap} 小於 {settings.SupportGap}");
                }
            }
        }
    });

    [Fact]
    public void SlopesWithinTheAngle_NeverNeedSupport() => Property.Check(1302, 40, random =>
    {
        // 往上擴張的錐台，最陡的方向不超過 45°。
        int n = random.Next(3, 40);
        double r = random.Range(3, 15), height = random.Range(4, 15), reach = height * Math.Tan(random.Range(0, 45) * Math.PI / 180);
        var bottom = Enumerable.Range(0, n).Select(i => new Vec3(r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n), 0)).ToArray();
        double factor = 1 + reach / (r * Math.Cos(Math.PI / n)); // 內切圓半徑每高一單位增加 tan θ。
        Vec3[] vertices = [.. bottom, .. bottom.Select(v => new Vec3(v.X * factor, v.Y * factor, height))];
        var triangles = new List<Triangle>();
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            triangles.Add(new(i, j, j + n));
            triangles.Add(new(i, j + n, i + n));
            if (i > 1)
            {
                triangles.Add(new(0, i, i - 1));
                triangles.Add(new(n, n + i - 1, n + i));
            }
        }

        double first = random.Range(0.1, 0.4), h = random.Range(0.1, 0.4);
        var layers = TestSlices.Generate(new Mesh(vertices, [.. triangles]), new PrintSettings { FirstLayerHeight = first, LayerHeight = h }).Paths;
        Assert.All(layers, l => Assert.True(l.Support.IsEmpty, $"第 {l.Layer} 層出現支撐"));
    });
}
