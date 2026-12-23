using LayerSmith.App.Views;
using LayerSmith.Core.Import;
using LayerSmith.Core.Settings;
using LayerSmith.Presenters;

namespace LayerSmith.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show($"程式發生未預期的錯誤，剛才的操作可能沒有完成。\n\n{e.Exception}", "切片工坊", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(CreateMainForm(ProfileStore.CreateDefault(), args));
    }

    /// <summary>組合畫面與 Presenter。files 為啟動時要開啟的模型或 G-code。</summary>
    internal static MainForm CreateMainForm(IProfileStore store, IReadOnlyList<string> files)
    {
        var form = new MainForm();
        var dialog = new SettingsDialog(form);
        var workspace = new Workspace();
        SettingsPresenter? settings = null;
        var main = new MainPresenter(form, form, store, workspace, () => settings!.Open());
        settings = new SettingsPresenter(dialog, form, store, workspace);
        var models = new ModelPresenter(form.ModelPanel, form.Scene, form, workspace);
        _ = new PlacementPresenter(form.PlacementPanel, form.Scene, form, workspace);
        var preview = new PreviewPresenter(form.Preview, workspace);
        var slice = new SlicePresenter(form.SlicePanel, form, form, workspace, preview.GoToLayer);

        form.Shown += async (_, _) =>
        {
            main.Start();
            string[] modelFiles = [.. files.Where(ModelImporter.IsSupported)];
            await models.ImportAsync(modelFiles, LengthUnit.Millimeter);
            foreach (string gcode in files.Except(modelFiles).Take(1))
            {
                await main.OpenGcodeAsync(gcode);
            }
        };
        form.FormClosing += async (_, e) =>
        {
            if (!slice.Running.IsCompleted)
            {
                e.Cancel = true; // 先等背景工作取消並清掉暫存檔，再關閉。
                slice.Cancel();
                await slice.Running;
                form.Close();
            }
        };
        form.Disposed += (_, _) => dialog.Dispose();
        return form;
    }
}
