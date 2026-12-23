using LayerSmith.Core.Geometry;
using LayerSmith.Core.Import;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;
using LayerSmith.Core.Toolpaths;
using LayerSmith.Presenters;
using LayerSmith.Samples;
using LayerSmith.Tests.Support;

namespace LayerSmith.Tests.Presenters;

public class ImportFlowTests : IDisposable
{
    private readonly Harness _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public void Start_AllowsOnlyTheFirstStep()
    {
        Assert.Equal((WorkStep.Import, false, false), _app.MainView.State);
        _app.MainView.Request(WorkStep.Slice);
        Assert.Equal(WorkStep.Import, _app.Main.Step);
        Assert.False(_app.SliceView.State.CanSlice);
    }

    [Fact]
    public async Task Import_ListsModelAndUnlocksNextSteps()
    {
        string path = _app.WriteFile("cube.stl", StlWriter.ToBinary(ModelFactory.Cube(20)));
        await _app.Models.ImportAsync([path], LengthUnit.Millimeter);
        Assert.Equal(["cube.stl"], _app.ModelView.Names);
        Assert.Equal("共 1 個模型。", _app.MainView.Status);
        Assert.Contains("沒有發現問題", _app.ModelView.Summary);
        Assert.Contains("20 × 20 × 20 mm", _app.ModelView.Summary);
        Assert.Equal((WorkStep.Import, true, true), _app.MainView.State);
        Assert.Equal(new Vec3(110, 110, 10), _app.Scene.Focus!.Value.Center);
        Assert.Null(_app.ModelView.Busy[^1]);
    }

    [Fact]
    public async Task Import_InInches_Scales()
    {
        string path = _app.WriteFile("cube.stl", StlWriter.ToBinary(ModelFactory.Cube(1)));
        await _app.Models.ImportAsync([path], LengthUnit.Inch);
        Assert.Contains("25.4 × 25.4 × 25.4", _app.ModelView.Summary);
    }

    [Fact]
    public async Task Import_ReportsBadFilesButKeepsGoodOnes()
    {
        byte[] good = StlWriter.ToBinary(ModelFactory.Cube(20));
        string[] paths = [_app.WriteFile("bad.stl", good[..^30]), _app.WriteFile("good.stl", good), Path.Combine(_app.Folder, "missing.stl")];
        await _app.Models.ImportAsync(paths, LengthUnit.Millimeter);
        Assert.Equal(["good.stl"], _app.ModelView.Names);
        string error = Assert.Single(_app.Dialogs.Errors);
        Assert.Contains("「bad.stl」", error);
        Assert.Contains("「missing.stl」：找不到檔案", error);
        Assert.Null(_app.ModelView.Busy[^1]);
    }

    [Fact]
    public void UnfixableHole_IsMarkedAtItsPlacedPosition()
    {
        _app.Add("hole.stl", ModelFactory.SphereWithLargeHole());
        Assert.Contains("無法自動修復", _app.ModelView.Summary);
        Assert.Contains(_app.ModelView.Issues, i => i.Status == IssueStatus.NotFixed && i.HasLocation);
        Assert.NotEmpty(_app.Scene.Marks);
        var bounds = _app.Workspace.Selected!.PlacedBounds;
        var marked = Marked();
        Assert.All(_app.Scene.Marks, m => Assert.Equal(MarkStyle.NotFixed, m.Style));
        Assert.True(bounds.Contains(marked));

        _app.PlacementView.Move(50, 60); // 標示必須跟著模型移動。
        Assert.True(_app.Workspace.Selected!.PlacedBounds.Contains(Marked()));
        Assert.Equal(marked.Min.X - 60, Marked().Min.X, 9);

        Bounds3 Marked() => _app.Scene.Marks.SelectMany(m => m.Points).Aggregate(Bounds3.Empty, (b, p) => b.Include(p));
    }

    [Fact]
    public void SelectingAnIssue_FocusesTheCameraAndHighlightsIt()
    {
        _app.Add("hole.stl", ModelFactory.SphereWithLargeHole());
        int index = _app.ModelView.Issues.ToList().FindIndex(i => i.Status == IssueStatus.NotFixed);
        _app.ModelView.SelectIssue(index);
        Assert.Contains(_app.Scene.Marks, m => m.Style == MarkStyle.Active);
        Assert.True(_app.Workspace.Selected!.PlacedBounds.Contains(_app.Scene.Focus!.Value));
    }

    [Fact]
    public void RemovingTheLastModel_ReturnsToTheFirstStep()
    {
        _app.Add("a", ModelFactory.Cube(20));
        _app.MainView.Request(WorkStep.Place);
        Assert.Equal(WorkStep.Place, _app.Main.Step);
        _app.ModelView.Remove();
        Assert.Equal((WorkStep.Import, false, false), _app.MainView.State);
        Assert.Empty(_app.Scene.Models);
        Assert.Empty(_app.Scene.Marks);
        Assert.Null(_app.PlacementView.Info);
    }
}

public class PlacementFlowTests : IDisposable
{
    private readonly Harness _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task NewModels_AreCenteredAndDoNotOverlap()
    {
        for (int i = 0; i < 6; i++)
        {
            _app.Add($"m{i}", ModelFactory.Cube(40));
        }

        await _app.Placement.Checking;
        Assert.Empty(_app.PlacementView.Warnings);
        Assert.Equal((110, 110), (_app.Workspace.Models[0].Placement.X, _app.Workspace.Models[0].Placement.Y));
    }

    [Fact]
    public async Task OverlapAndOutOfRange_AreReportedAndCleared()
    {
        _app.Add("a", ModelFactory.Cube(20));
        _app.Add("b", ModelFactory.Cube(20));
        _app.PlacementView.Move(115, 110);
        await _app.Placement.Checking;
        Assert.Contains("互相重疊", Assert.Single(_app.PlacementView.Warnings));

        _app.PlacementView.Move(5, 110);
        await _app.Placement.Checking;
        Assert.Contains("超出列印範圍", Assert.Single(_app.PlacementView.Warnings));

        _app.PlacementView.Center();
        _app.PlacementView.Move(60, 60);
        await _app.Placement.Checking;
        Assert.Empty(_app.PlacementView.Warnings);
    }

    [Fact]
    public async Task ChangingThePrinter_RechecksTheVolume()
    {
        _app.Add("a", ModelFactory.Cube(20));
        _app.Workspace.Library = _app.Workspace.Library with { Printers = [new PrinterProfile { BedX = 100, BedY = 100 }] };
        await _app.Placement.Checking;
        Assert.Equal(100, _app.Scene.Volume.X);
        Assert.Single(_app.PlacementView.Warnings);
    }

    [Fact]
    public void ScaleAndRotate_UpdateTheShownSize()
    {
        _app.Add("a", ModelFactory.Box(default, new Vec3(10, 20, 30)));
        _app.PlacementView.Scale(200);
        _app.PlacementView.Rotate(new Vec3(1, 0, 0), 90);
        var size = _app.PlacementView.Info!.Size;
        Assert.Equal((20, 60, 40), (Math.Round(size.X, 9), Math.Round(size.Y, 9), Math.Round(size.Z, 9)));
        Assert.Equal(200, _app.PlacementView.Info.ScalePercent, 9);
        _app.PlacementView.Reset();
        Assert.Equal(30, _app.PlacementView.Info.Size.Z, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1e9)]
    public void InvalidScale_IsExplainedAndIgnored(double percent)
    {
        _app.Add("a", ModelFactory.Cube(20));
        _app.PlacementView.Scale(percent);
        Assert.Contains("縮放比例", Assert.Single(_app.Dialogs.Errors));
        Assert.Equal(100, _app.PlacementView.Info!.ScalePercent);
    }

    [Fact]
    public void Click_SelectsTheNearestModel()
    {
        _app.Add("near", ModelFactory.Cube(20));
        _app.Add("far", ModelFactory.Cube(20));
        _app.PlacementView.Move(110, 180);
        _app.Scene.Click(new Vec3(110, -100, 10), new Vec3(0, 1, 0));
        Assert.Equal(0, _app.Workspace.SelectedIndex);
        _app.Scene.Click(new Vec3(110, 400, 10), new Vec3(0, -1, 0));
        Assert.Equal(1, _app.Workspace.SelectedIndex);
        _app.Scene.Click(new Vec3(-50, -50, 10), new Vec3(0, 0, 1)); // 點空白處不改變選取。
        Assert.Equal(1, _app.Workspace.SelectedIndex);
    }

    [Fact]
    public void LayFlat_TurnsTheClickedFaceDown()
    {
        _app.Add("a", ModelFactory.Box(default, new Vec3(10, 20, 30)));
        _app.PlacementView.Scale(150);
        _app.PlacementView.ToggleLayFlat();
        Assert.True(_app.Scene.Picking);
        _app.Scene.Click(new Vec3(300, 110, 5), new Vec3(-1, 0, 0)); // 點 +X 面，原本的寬度變成高度。
        Assert.False(_app.Scene.Picking);
        Assert.Equal(15, _app.PlacementView.Info!.Size.Z, 9);
        Assert.Equal(0, _app.Workspace.Selected!.PlacedBounds.Min.Z, 9);
    }
}

public class SliceFlowTests : IDisposable
{
    private readonly Harness _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Slice_ShowsResultAndPreview()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        await _app.Slice.SliceAsync();
        Assert.Contains("99 層", _app.SliceView.Summary);
        Assert.Equal((true, false, true), _app.SliceView.State);
        Assert.Equal(99, _app.PreviewView.LayerCount);
        Assert.Equal(new PlanExtent(100.225, 100.225, 119.775, 119.775), _app.PreviewView.Extent);
        Assert.Equal(1, _app.SliceView.Progress[^1]);
        Assert.Equal(_app.SliceView.Progress.Order(), _app.SliceView.Progress);
    }

    [Fact]
    public async Task ChangingModelsOrSettings_DiscardsTheOldResult()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        await _app.Slice.SliceAsync();
        _app.PlacementView.Move(50, 50);
        Assert.False(_app.SliceView.State.CanExport);
        Assert.Null(_app.PreviewView.Layer);

        await _app.Slice.SliceAsync();
        Assert.True(_app.SliceView.State.CanExport);
        _app.MainView.ChooseMaterial("PETG");
        Assert.False(_app.SliceView.State.CanExport);
    }

    [Fact]
    public async Task Cancel_LeavesNoResult()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        _app.SliceView.OnProgress = fraction =>
        {
            if (fraction > 0.3)
            {
                _app.SliceView.Cancel();
            }
        };
        await _app.Slice.SliceAsync();
        Assert.Equal("已取消切片。", _app.SliceView.Stage);
        Assert.Equal((true, false, false), _app.SliceView.State);
        Assert.Null(_app.Workspace.Preview);
        Assert.Empty(_app.Dialogs.Errors);
    }

    [Fact]
    public async Task Export_WritesFileThatOpensWithTheSameNumbers()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        await _app.Slice.SliceAsync();
        var sliced = _app.Workspace.Preview!;
        _app.Dialogs.SavePath = Path.Combine(_app.Folder, "cube.gcode");
        await _app.Slice.ExportAsync();
        Assert.Empty(_app.Dialogs.Confirmations); // 沒有警告時不打擾使用者。
        Assert.Contains("已匯出", _app.SliceView.Stage);

        await _app.Main.OpenGcodeAsync(_app.Dialogs.SavePath);
        var opened = _app.Workspace.Preview!;
        Assert.NotSame(sliced, opened);
        Assert.Equal(WorkStep.Slice, _app.Main.Step);
        Assert.Equal(sliced.FilamentMm, opened.FilamentMm, 3);
        MeshExtensions.AssertRelative(sliced.Seconds, opened.Seconds, 1e-3);
        Assert.False(_app.SliceView.State.CanExport); // 讀回的檔案沒有可重新匯出的內容。
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Export_AsksOnceWhenThereAreWarnings(bool answer)
    {
        _app.Add("wall.stl", ModelFactory.ThinWall());
        _app.PlacementView.Move(0, 110);
        await _app.Slice.SliceAsync();
        _app.Dialogs.Answer = answer;
        _app.Dialogs.SavePath = Path.Combine(_app.Folder, "wall.gcode");
        await _app.Slice.ExportAsync();
        string question = Assert.Single(_app.Dialogs.Confirmations);
        Assert.Contains("超出列印範圍", question);
        Assert.Contains("太薄", question);
        Assert.Equal(answer, File.Exists(_app.Dialogs.SavePath));
    }

    [Fact]
    public async Task BlockingError_DisablesExport()
    {
        _app.Add("hole.stl", ModelFactory.SphereWithLargeHole());
        await _app.Slice.SliceAsync();
        Assert.Contains(_app.SliceView.Rows, r => r.IsError && r.Text.Contains("無法封閉"));
        Assert.False(_app.SliceView.State.CanExport);
        _app.Dialogs.SavePath = Path.Combine(_app.Folder, "x.gcode");
        await _app.Slice.ExportAsync();
        Assert.False(File.Exists(_app.Dialogs.SavePath));
    }

    [Fact]
    public async Task UnwritableTarget_IsExplained()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        await _app.Slice.SliceAsync();
        _app.Dialogs.SavePath = Path.Combine(_app.Folder, "missing", "cube.gcode");
        await _app.Slice.ExportAsync();
        Assert.Contains("匯出失敗", Assert.Single(_app.Dialogs.Errors));
        Assert.Equal((true, false, true), _app.SliceView.State); // 可以換個位置再試一次。
    }

    [Fact]
    public async Task BadPlaceholder_IsExplained()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        _app.Workspace.Library = _app.Workspace.Library with { Printers = [new PrinterProfile { StartGcode = "M104 S{temp}" }] };
        await _app.Slice.SliceAsync();
        Assert.Contains("{temp}", Assert.Single(_app.Dialogs.Errors));
    }

    [Fact]
    public async Task OpeningABrokenGcode_KeepsTheCurrentStep()
    {
        await _app.Main.OpenGcodeAsync(_app.WriteFile("bad.gcode", "G1 X1 Yabc\n"u8.ToArray()));
        Assert.Contains("「bad.gcode」", Assert.Single(_app.Dialogs.Errors));
        Assert.Equal(WorkStep.Import, _app.Main.Step);
    }

    [Theory]
    [InlineData(10, "不到 1 分鐘")]
    [InlineData(150, "2 分鐘")]
    [InlineData(3599, "1 小時 0 分鐘")]
    [InlineData(7380, "2 小時 3 分鐘")]
    public void FormatTime_IsReadable(double seconds, string expected) => Assert.Equal(expected, SlicePresenter.FormatTime(seconds));
}

public class PreviewFlowTests : IDisposable
{
    private readonly Harness _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Sliders_ChangeLayerAndProgress()
    {
        _app.Add("cube.stl", ModelFactory.Cube(20));
        await _app.Slice.SliceAsync();
        _app.PreviewView.SetLayer(42);
        Assert.Equal(42, _app.PreviewView.Layer!.Layer.Index);
        Assert.Null(_app.PreviewView.Layer.Cut);
        Assert.Contains("第 42 層", _app.PreviewView.Caption);
        Assert.Contains("8.70 mm", _app.PreviewView.Caption);

        _app.PreviewView.SetProgress(0.5);
        Assert.NotNull(_app.PreviewView.Layer.Cut);
        _app.PreviewView.SetLayer(43); // 換層後從整層開始看。
        Assert.Null(_app.PreviewView.Layer.Cut);
        _app.PreviewView.SetLayer(5000);
        Assert.Equal(98, _app.PreviewView.Layer.Layer.Index);
    }

    [Fact]
    public async Task SelectingAWarning_JumpsToItsWorstLayerAndOutlinesTheArea()
    {
        _app.Add("wall.stl", ModelFactory.ThinWall());
        await _app.Slice.SliceAsync();
        int row = _app.SliceView.Rows.ToList().FindIndex(r => r.Text.Contains("太薄"));
        _app.SliceView.SelectRow(row);
        Assert.Equal(_app.SliceView.Rows[row].Layer, _app.PreviewView.Sliders.Layer);
        Assert.NotEmpty(_app.PreviewView.Layer!.ThinAreas);
    }

    [Fact]
    public void Cut_FollowsExtrudedLength()
    {
        PlannedPath Line(int x0, int x1) => new(PathKind.Infill, [new(x0, 0), new((x0 + x1) / 2, 0), new(x1, 0)], 1800, false, 1);
        var layer = new PlannedLayer(0, 300, [Line(0, 10_000), Line(20_000, 50_000)]);
        Assert.Equal(new LayerCut(0, 0, new GridPoint(0, 0)), PreviewPresenter.CutAt(layer, 0));
        Assert.Equal(new LayerCut(0, 1, new GridPoint(8_000, 0)), PreviewPresenter.CutAt(layer, 0.2));
        Assert.Equal(new LayerCut(1, 0, new GridPoint(30_000, 0)), PreviewPresenter.CutAt(layer, 0.5));
        Assert.Equal(new LayerCut(2, 0, new GridPoint(50_000, 0)), PreviewPresenter.CutAt(layer, 1));
        Assert.Equal(new LayerCut(0, 0, default), PreviewPresenter.CutAt(new PlannedLayer(0, 300, []), 0.5));
    }
}

public class SettingsFlowTests : IDisposable
{
    private readonly Harness _app = new();

    public SettingsFlowTests() => _app.MainView.OpenSettings();

    public void Dispose() => _app.Dispose();

    [Fact]
    public void Save_AppliesAndPersists()
    {
        _app.SettingsView.Edit("InfillDensity", "35");
        _app.SettingsView.Edit("SupportEnabled", "False");
        Assert.Equal(0.2, _app.Workspace.Library.Settings.InfillDensity); // 儲存前不生效。
        _app.SettingsView.Save();
        Assert.False(_app.SettingsView.IsOpen);
        Assert.Equal(0.35, _app.Workspace.Library.Settings.InfillDensity, 12);
        Assert.Equal(_app.Store.Saved, _app.Workspace.Library);
        Assert.Contains("填充 35%・支撐關閉", _app.SliceView.Settings);
    }

    [Theory]
    [InlineData("abc", "不是有效的數字")]
    [InlineData("0,2", "不是有效的數字")]
    [InlineData("99", "必須介於")]
    [InlineData("NaN", "必須介於")]
    public void InvalidValue_BlocksSaving(string text, string message)
    {
        _app.SettingsView.Edit("LayerHeight", text);
        Assert.Contains(message, Assert.Single(_app.SettingsView.Errors));
        _app.SettingsView.Save();
        Assert.True(_app.SettingsView.IsOpen);
        Assert.Equal(new ProfileLibrary().Settings, _app.Store.Saved.Settings);
        _app.SettingsView.Edit("LayerHeight", "0.15");
        Assert.Empty(_app.SettingsView.Errors);
    }

    [Fact]
    public void UnreadableInput_IsKeptWhenSwitchingPages()
    {
        _app.SettingsView.Edit("LayerHeight", "abc");
        _app.SettingsView.ChoosePage(SettingsPage.Printer);
        Assert.Equal(SettingsPage.Quality, _app.SettingsView.Page);
        Assert.Equal("abc", _app.SettingsView.TextOf("LayerHeight"));
    }

    [Fact]
    public void Profiles_CanBeCopiedRenamedAndRemoved()
    {
        var view = _app.SettingsView;
        view.ChoosePage(SettingsPage.Printer);
        view.Add();
        Assert.Equal(2, view.Profiles.Count);
        Assert.Equal(1, view.Selected);
        view.Edit("Name", "通用 Marlin 印表機"); // 途中與另一筆同名，之後的編輯仍須套用到這一筆。
        Assert.Contains("名稱重複", Assert.Single(view.Errors));
        view.Edit("Name", "社區 A 機");
        view.Edit("BedX", "300");
        view.Save();
        Assert.Equal(["通用 Marlin 印表機", "社區 A 機"], _app.Workspace.Library.Printers.Select(p => p.Name));
        Assert.Equal([220, 300], _app.Workspace.Library.Printers.Select(p => p.BedX));
        Assert.Equal("社區 A 機", _app.MainView.Printer);
        Assert.Equal(300, _app.Scene.Volume.X);

        _app.MainView.OpenSettings();
        view.ChoosePage(SettingsPage.Printer);
        view.Remove();
        view.Remove(); // 至少保留一個。
        view.Save();
        Assert.Single(_app.Workspace.Library.Printers);
    }

    [Fact]
    public void EveryField_RoundTripsItsOwnText()
    {
        foreach (var page in Enum.GetValues<SettingsPage>())
        {
            _app.SettingsView.ChoosePage(page);
            foreach (var field in _app.SettingsView.Fields)
            {
                _app.SettingsView.Edit(field.Key, field.Text);
            }
        }

        Assert.Empty(_app.SettingsView.Errors);
        _app.SettingsView.Save();
        Assert.Equal(new ProfileLibrary().Settings, _app.Store.Saved.Settings);
        Assert.Equal(new ProfileLibrary().Printers, _app.Store.Saved.Printers);
        Assert.Equal(new ProfileLibrary().Materials, _app.Store.Saved.Materials);
    }

    [Fact]
    public void FailedSave_KeepsTheDialogOpen()
    {
        _app.Store.Failure = new UnauthorizedAccessException();
        _app.SettingsView.Edit("WallCount", "3");
        _app.SettingsView.Save();
        Assert.True(_app.SettingsView.IsOpen);
        Assert.Contains("沒有權限", Assert.Single(_app.Dialogs.Errors));
        Assert.Equal(2, _app.Workspace.Library.Settings.WallCount);
    }

    [Fact]
    public void DamagedProfileFile_IsExplainedAtStartup()
    {
        var dialogs = new FakeDialogs();
        new MainPresenter(new FakeMainView(), dialogs, new MemoryStore { Warning = "設定檔無法使用" }, new Workspace(), () => { }).Start();
        new MainPresenter(new FakeMainView(), dialogs, new MemoryStore { Failure = new IOException("x") }, new Workspace(), () => { }).Start();
        Assert.Equal(2, dialogs.Errors.Count);
    }
}

public class OrbitCameraTests
{
    [Fact]
    public void RayThroughAPixel_PassesThroughThePointDrawnThere()
    {
        Property.Check(9001, 200, random =>
        {
            var camera = new OrbitCamera(
                new Vec3(random.Range(-50, 50), random.Range(-50, 50), random.Range(-50, 50)), random.Range(50, 500), random.Range(0, 360), random.Range(-85, 85));
            var point = camera.Target + new Vec3(random.Range(-10, 10), random.Range(-10, 10), random.Range(-10, 10));
            var (x, y, depth) = Project(camera.ViewProjection(800, 600), point);
            Assert.InRange(depth, -1, 1);
            var ray = camera.RayThrough((x + 1) / 2 * 800, (1 - y) / 2 * 600, 800, 600);
            var toPoint = point - camera.Position;
            Assert.True(Vec3.Cross(toPoint, ray).Length < 0.01, $"偏離 {Vec3.Cross(toPoint, ray).Length}");
            Assert.True(Vec3.Dot(toPoint, ray) > 0);
        });
    }

    [Fact]
    public void Focus_KeepsTheWholeBoxVisible()
    {
        var camera = OrbitCamera.Framing(new Bounds3(new Vec3(0, 0, 0), new Vec3(220, 220, 250)));
        foreach (double x in new[] { 0, 220 })
        {
            foreach (double y in new[] { 0, 220 })
            {
                foreach (double z in new[] { 0, 250 })
                {
                    var (px, py, _) = Project(camera.ViewProjection(800, 600), new Vec3(x, y, z));
                    Assert.InRange(px, -1, 1);
                    Assert.InRange(py, -1, 1);
                }
            }
        }
    }

    [Fact]
    public void Pan_MovesTheTargetWithTheCursor()
    {
        var camera = new OrbitCamera(default, 200);
        var (x, y, _) = Project(camera.Pan(80, -60, 600).ViewProjection(800, 600), default);
        Assert.Equal(480, (x + 1) / 2 * 800, 1);
        Assert.Equal(240, (1 - y) / 2 * 600, 1);
    }

    private static (double X, double Y, double Depth) Project(float[] m, Vec3 p)
    {
        double At(int row) => m[row] * p.X + m[row + 4] * p.Y + m[row + 8] * p.Z + m[row + 12];
        return (At(0) / At(3), At(1) / At(3), At(2) / At(3));
    }
}
