using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using LayerSmith.App.Views;
using LayerSmith.Core.Settings;
using LayerSmith.Samples;

namespace LayerSmith.App.Tests;

/// <summary>
/// 以真正的視窗走一次流程；不檢查外觀，只確認畫面與 Presenter 正確接上。
/// 測試不在主執行緒執行，OpenGL 必定建立失敗，正好驗證 3D 不可用時其他功能照常。
/// </summary>
public class MainFormTests
{
    [Fact]
    public void Window_ImportsPlacesAndSlices() => RunWithForm([SaveCube()], async form =>
    {
        await Until(() => Texts<ListBox>(form.ModelPanel).Contains("cube.stl"), "匯入模型");
        Assert.NotNull(form.Scene.Failure);
        Assert.Contains(Texts<Label>(form.Scene), t => t.Contains("無法顯示 3D 畫面"));
        Click(form, "2　擺放");
        Assert.True(form.PlacementPanel.Visible);
        Click(form.PlacementPanel, "繞 X");
        Click(form, "3　切片與預覽");
        Assert.True(form.Preview.Visible);
        Click(form.SlicePanel, "切片");
        await Until(() => Texts<Label>(form.SlicePanel).Any(t => t.Contains("99 層")), "切片完成");
        Assert.Contains(Texts<Label>(form.Preview), t => t.Contains("第 0 層（共 99 層）"));
        All<TrackBar>(form.Preview).Single(t => t.Orientation == Orientation.Vertical).Value = 42;
        Assert.Contains(Texts<Label>(form.Preview), t => t.Contains("第 42 層"));
    });

    [Fact]
    public void ClosingWhileSlicing_WaitsForTheJobToStop() => RunWithForm([SaveCube()], async form =>
    {
        await Until(() => Texts<ListBox>(form.ModelPanel).Contains("cube.stl"), "匯入模型");
        Click(form, "3　切片與預覽");
        Click(form.SlicePanel, "切片"); // 隨即由 RunWithForm 關閉視窗。
    });

    private static string SaveCube()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("layersmith-app-").FullName, "cube.stl");
        File.WriteAllBytes(path, StlWriter.ToBinary(ModelFactory.Cube(20)));
        return path;
    }

    private static void RunWithForm(string[] files, Func<MainForm, Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
            using var form = Program.CreateMainForm(new MemoryStore(), files);
            form.Shown += async (_, _) =>
            {
                try
                {
                    await body(form);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                form.Close();
            };
            try
            {
                Application.Run(form);
            }
            catch (Exception ex)
            {
                failure ??= ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "視窗沒有在時限內關閉。");
        Directory.Delete(Path.GetDirectoryName(files[0])!, recursive: true);
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (int i = 0; i < 400; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"等不到：{what}");
    }

    private static void Click(Control root, string text)
    {
        var button = All<ButtonBase>(root).Single(b => b.Text == text);
        Assert.True(button.Enabled, $"「{text}」無法點選");
        switch (button)
        {
            case Button b:
                b.PerformClick();
                break;
            case RadioButton r:
                r.PerformClick();
                break;
        }
    }

    private static IEnumerable<string> Texts<T>(Control root)
        where T : Control => All<T>(root).SelectMany(c => c is ListBox list ? list.Items.Cast<object>().Select(i => i.ToString()!) : [c.Text]);

    private static IEnumerable<T> All<T>(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => All<T>(c).Concat(c is T match ? [match] : []));

    private sealed class MemoryStore : IProfileStore
    {
        private ProfileLibrary _library = new();

        public ProfileLoadResult Load() => new(_library, null);

        public void Save(ProfileLibrary library) => _library = library;
    }
}
