using System.Text.RegularExpressions;
using LayerSmith.Core.Gcode;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Timing;
using LayerSmith.Core.Toolpaths;
using LayerSmith.Reference;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Gcode;

public class GcodeWriterTests
{
    private static readonly TestPrint Cube = TestPrint.Create(ModelFactory.Cube(20));

    [Fact]
    public void Output_UsesAbsolutePositionAndRelativeExtrusion()
    {
        string[] lines = Cube.ToGcode().Split('\n');
        int first = Array.FindIndex(lines, l => l.StartsWith("G0", StringComparison.Ordinal));
        Assert.Contains("G90", lines[..first]);
        Assert.Contains("M83", lines[..first]);
        Assert.Contains("G21", lines[..first]);
    }

    [Fact]
    public void Numbers_HaveFixedDecimals()
    {
        var pattern = new Regex(@"^(G0 Z\d+\.\d{3} F\d+|G0 X-?\d+\.\d{3} Y-?\d+\.\d{3} F\d+|G1 X-?\d+\.\d{3} Y-?\d+\.\d{3} E\d+\.\d{5} F\d+|G1 E-?\d+\.\d{5} F\d+)$");
        string text = Cube.ToGcode();
        string body = text[text.IndexOf(";LAYER:0", StringComparison.Ordinal)..text.IndexOf(";END_GCODE_BEGIN", StringComparison.Ordinal)];
        Assert.All(body.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l[0] == 'G'), l => Assert.Matches(pattern, l));
    }

    [Fact]
    public void NegativeCoordinates_AreFormattedCorrectly()
    {
        var path = new PlannedPath(PathKind.OuterWall, [new(-5, -1500), new(-12345, 7)], 1200, false, 0.5);
        var plan = new PrintPlan([new PlannedLayer(0, 300, [path])], new MotionSettings(9000, 600, 2100, 0.8, 1000));
        var text = new StringWriter();
        GcodeWriter.Write(text, plan, new PrinterProfile(), new MaterialProfile(), 1);
        Assert.Contains("G0 X-0.005 Y-1.500 F9000\n", text.ToString());
        Assert.Contains("G1 X-12.345 Y0.007 E0.50000 F1200\n", text.ToString());
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    [InlineData("fr-FR")]
    public void Output_IsIndependentOfCulture(string culture)
    {
        string expected = Cube.ToGcode();
        using var _ = new CultureScope(culture);
        Assert.Equal(expected, TestPrint.Create(ModelFactory.Cube(20)).ToGcode());
    }

    [Fact]
    public void Temperatures_AreSubstituted()
    {
        string text = TestPrint.Create(ModelFactory.Cube(5), material: new MaterialProfile { NozzleTemperature = 231, BedTemperature = 77 }).ToGcode();
        Assert.Contains("M109 S231\n", text);
        Assert.Contains("M190 S77\n", text);
        Assert.DoesNotContain('{', text);
    }

    [Fact]
    public void UnknownPlaceholder_IsRejected()
    {
        var error = Assert.Throws<GcodeFormatException>(() => GcodeWriter.ExpandPlaceholders("M104 S{temp}", new MaterialProfile()));
        Assert.Contains("temp", error.Message);
    }

    [Fact]
    public void Fan_StartsOnSecondLayer()
    {
        string text = TestPrint.Create(ModelFactory.Cube(5), material: new MaterialProfile { FanSpeed = 0.5 }).ToGcode();
        Assert.Contains(";LAYER:1\nM106 S128\n", text);
        Assert.Single(Regex.Matches(text, "M106"));
    }

    [Fact]
    public void Output_ContainsNoCarriageReturns() => Assert.DoesNotContain('\r', Cube.ToGcode());
}

public class ExtrusionTests
{
    [Fact]
    public void Retractions_ArePairedAndEqual() => Property.Check(1502, 30, random =>
    {
        var print = TestPrint.Random(random);
        var moves = ReferenceGcode.Run(print.ToGcode(), 1000).FilamentOnlyMoves;
        Assert.True(moves.Count % 2 == 0, "結尾留下未配對的回抽");
        double expected = Math.Round(print.Printer.RetractLength, 5);
        for (int i = 0; i < moves.Count; i += 2)
        {
            Assert.Equal(-expected, moves[i], 9);
            Assert.Equal(expected, moves[i + 1], 9);
        }
    });

    [Fact]
    public void CumulativeExtrusion_NeverDriftsFromTheory() => Property.Check(1601, 40, random =>
    {
        var print = TestPrint.Random(random);
        string text;
        using (new CultureScope("de-DE"))
        {
            text = print.ToGcode();
        }

        Assert.Equal(print.ToGcode(), text);
        double theory = 0, previousLength = 0;
        foreach (var point in ReferenceGcode.Run(text, 1000).Checkpoints)
        {
            theory += (point.PathLength - previousLength) * print.FilamentPerMm(point.Layer);
            previousLength = point.PathLength;
            Assert.True(Math.Abs(theory - point.ExtrudedLength) <= 1e-5, $"第 {point.Line} 行：{point.ExtrudedLength} 與理論 {theory} 不符");
        }
    });

    [Fact]
    public void LongPrint_StaysWithinRoundingError()
    {
        var print = TestPrint.Create(ModelFactory.Sphere(20, 200, 100), new PrintSettings { InfillDensity = 0.5 });
        var last = ReferenceGcode.Run(print.ToGcode(), 1000);
        Assert.True(last.Checkpoints.Count > 50_000);
        Assert.True(Math.Abs(print.Plan.FilamentMm - last.Checkpoints[^1].ExtrudedLength) <= 1e-5);
    }

    [Theory]
    [InlineData(0.4, 1)]
    [InlineData(0.45, 2)]
    [InlineData(0.6, 3)]
    public void SolidCube_ExtrudesItsOwnVolume(double width, int walls)
    {
        var print = TestPrint.Create(ModelFactory.Cube(20), new PrintSettings { InfillDensity = 1, LineWidth = width, WallCount = walls });
        double filament = ReferenceGcode.Run(print.ToGcode(), 1000).Paths.Sum(p => p.Filament);
        double volume = filament * Math.PI * 1.75 * 1.75 / 4;
        MeshExtensions.AssertRelative(8000, volume, 0.03);
    }
}

public class GcodeReaderTests
{
    private static GcodeFile Read(string text) => GcodeReader.Read(new StringReader(text));

    [Fact]
    public void RoundTrip_RestoresEveryPath() => Property.Check(1801, 50, random =>
    {
        var print = TestPrint.Random(random);
        var file = Read(print.ToGcode());
        var expected = print.Plan.Layers.Where(l => l.Paths.Count > 0).ToArray();
        Assert.Equal(expected.Length, file.Plan.Layers.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            var actual = file.Plan.Layers[i];
            Assert.Equal((expected[i].Index, expected[i].Z, expected[i].Paths.Count), (actual.Index, actual.Z, actual.Paths.Count));
            foreach (var (a, b) in expected[i].Paths.Zip(actual.Paths))
            {
                Assert.Equal(a.Kind, b.Kind);
                Assert.Equal(a.Points, b.Points); // 計畫已量化到輸出精度，座標必須完全相同。
                Assert.Equal((a.Feed, a.RetractBefore, a.IsClosed), (b.Feed, b.RetractBefore, b.IsClosed));
                Assert.Equal(a.LengthMm, b.LengthMm, 9);
                Assert.True(Math.Abs(a.FilamentMm - b.FilamentMm) <= 1.1e-5);
            }
        }

        Assert.True(Math.Abs(print.Plan.FilamentMm - file.FilamentMm) <= 1e-5);
        Assert.Equal(TimeEstimator.Estimate(print.Plan), file.Seconds, 6);
        Assert.Empty(file.Warnings);
    });

    [Fact]
    public void RoundTrip_AgreesWithTheReferenceInterpreter() => Property.Check(1802, 25, random =>
    {
        string text = TestPrint.Random(random).ToGcode();
        var reference = ReferenceGcode.Run(text, 1000);
        var paths = Read(text).Plan.Layers.SelectMany(l => l.Paths).ToArray();
        Assert.Equal(reference.Paths.Count, paths.Length);
        for (int i = 0; i < paths.Length; i++)
        {
            Assert.Equal(reference.Paths[i].Points.Select(p => new GridPoint((int)Math.Round(p.X * 1000), (int)Math.Round(p.Y * 1000))), paths[i].Points);
            Assert.Equal(reference.Paths[i].Filament, paths[i].FilamentMm, 9);
            Assert.Equal(reference.Paths[i].AfterRetract, paths[i].RetractBefore);
        }
    });

    [Fact]
    public void TouchingPaths_StaySeparate()
    {
        PlannedPath Line(int from, int to) => new(PathKind.Infill, [new(from, 0), new(to, 0)], 1200, false, 0.1);
        var plan = new PrintPlan([new PlannedLayer(0, 200, [Line(0, 1000), Line(1000, 2000)])], new MotionSettings(9000, 600, 2100, 0.8, 1000));
        var text = new StringWriter();
        GcodeWriter.Write(text, plan, new PrinterProfile(), new MaterialProfile(), 1);
        Assert.Equal(2, Read(text.ToString()).Plan.Layers[0].Paths.Count);
    }

    [Fact]
    public void CustomStartExtrusion_IsCountedSeparately()
    {
        var printer = new PrinterProfile { StartGcode = "G28\nM83\nG1 X50 E5 F1000\nG1 X100 E5" };
        var print = TestPrint.Create(ModelFactory.Cube(5), printer: printer);
        var file = Read(print.ToGcode());
        Assert.Equal(10, file.CustomFilamentMm, 9);
        Assert.Equal(print.Plan.FilamentMm, file.FilamentMm, 1e-5);
        Assert.Equal(print.Plan.Layers[0].Paths.Count, file.Plan.Layers[0].Paths.Count);
    }

    [Fact]
    public void ForeignFile_WithAbsoluteExtrusion_IsRead()
    {
        var file = Read("M82\nG28\nG92 E0\nG1 Z0.2 F600\nG0 X0 Y0 F6000\n;TYPE:External perimeter\nG1 X10 Y0 E1.5 F1200\nG1 X10 Y10 E3\n" +
            "G1 E2 F2400\nG0 X0 Y5\nG1 E3 F2400\n;TYPE:Internal infill\nG1 X5 E3.5 F1800\nG92 E0\nG1 Z0.4\nG0 X0 Y0\nG1 X1 E0.2\n");
        Assert.Equal(2, file.Plan.Layers.Count);
        Assert.Equal([PathKind.OuterWall, PathKind.Infill], file.Plan.Layers[0].Paths.Select(p => p.Kind));
        Assert.Equal(3, file.Plan.Layers[0].Paths[0].FilamentMm, 9);
        Assert.True(file.Plan.Layers[0].Paths[1].RetractBefore);
        Assert.Equal(3.7, file.FilamentMm, 9);
        Assert.Equal(400, file.Plan.Layers[1].Z);
    }

    [Fact]
    public void RelativePositioning_IsSupported()
    {
        var file = Read("G91\nG1 Z0.2 F600\nG0 X5 Y5 F6000\nG1 X10 E1 F1200\nG1 Y-2 E0.2\n");
        Assert.Equal([new(5000, 5000), new(15000, 5000), new(15000, 3000)], Assert.Single(file.Plan.Layers[0].Paths).Points);
        Assert.Contains("未分類", Assert.Single(file.Warnings));
    }

    [Theory]
    [InlineData("G1 X1 E1\nG2 X5 Y5 I1 J1 E1\n", "第 2 行")]
    [InlineData("G20\nG1 X1 E1\n", "英吋")]
    [InlineData("G1 Xabc E1\n", "Xabc")]
    [InlineData("; 只有註解\nG28\n", "沒有任何列印路徑")]
    public void UnsupportedContent_ReportsReason(string text, string expected) =>
        Assert.Contains(expected, Assert.Throws<GcodeFormatException>(() => Read(text)).Message);
}

public class TimeEstimatorTests
{
    private static double Time(double acceleration, params Motion[] motions)
    {
        var estimator = new TimeEstimator(acceleration);
        foreach (var motion in motions)
        {
            estimator.Add(motion);
        }

        return estimator.Flush();
    }

    private static Motion Line(double x, double y, double speed) =>
        new(MotionType.Extrude, new GridPoint((int)(x * 1000), (int)(y * 1000)), 0, 0, (int)(speed * 60));

    [Theory]
    [InlineData(100, 50, 1000, 2.05)] // 梯形：100/50 + 50/1000
    [InlineData(1, 50, 1000, 0.0632455532)] // 三角形：2·√(L/a)
    public void SingleSegment_MatchesTheFormula(double length, double speed, double acceleration, double expected) =>
        Assert.Equal(expected, Time(acceleration, Line(length, 0, speed)), 8);

    [Fact]
    public void StraightContinuation_DoesNotSlowDown() =>
        Assert.Equal(Time(1000, Line(100, 0, 50)), Time(1000, Line(30, 0, 50), Line(70, 0, 50), Line(100, 0, 50)), 9);

    [Fact]
    public void RightAngle_StopsCompletely() =>
        Assert.Equal(2 * Time(1000, Line(50, 0, 50)), Time(1000, Line(50, 0, 50), Line(50, 50, 50)), 9);

    [Fact]
    public void ShortSegments_AreLimitedByAccelerationAcrossNeighbours()
    {
        // 100 段 0.1 mm 的直線等同一段 10 mm。
        var pieces = Enumerable.Range(1, 100).Select(i => Line(i * 0.1, 0, 200)).ToArray();
        Assert.Equal(Time(1000, Line(10, 0, 200)), Time(1000, pieces), 9);
    }

    [Fact]
    public void RetractionAndLift_StopTheHead()
    {
        double half = Time(1000, Line(50, 0, 50));
        var retract = new Motion(MotionType.Retract, default, 0, -80_000, 35 * 60);
        var lift = new Motion(MotionType.LiftZ, default, 200, 0, 600);
        double expected = 2 * half + 2 * Math.Sqrt(0.8 / 1000) + (0.2 / 10 + 10.0 / 1000); // 回抽未達巡航速度，Z 軸有。
        Assert.Equal(expected, Time(1000, Line(50, 0, 50), retract, lift, Line(100, 0, 50)), 9);
    }

    [Fact]
    public void Estimate_MatchesReference() => Property.Check(1901, 40, random =>
    {
        var print = TestPrint.Random(random);
        double expected = ReferenceGcode.Run(print.ToGcode(), print.Printer.Acceleration).Seconds;
        MeshExtensions.AssertRelative(expected, TimeEstimator.Estimate(print.Plan), 0.001);
    });
}
