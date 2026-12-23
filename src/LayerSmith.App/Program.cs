namespace LayerSmith.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Form { Text = "切片工坊 LayerSmith" });
    }
}
