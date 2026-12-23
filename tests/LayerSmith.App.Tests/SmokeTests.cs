using System.Reflection;

namespace LayerSmith.App.Tests;

public class SmokeTests
{
    [Fact]
    public void App_DoesNotReferenceForbiddenUiFrameworks()
    {
        string[] forbidden = ["PresentationFramework", "PresentationCore", "WindowsBase", "Microsoft.WinUI", "Avalonia", "Uno"];
        var references = Assembly.Load("LayerSmith").GetReferencedAssemblies().Select(a => a.Name!);
        Assert.DoesNotContain(references, name => forbidden.Any(f => name.StartsWith(f, StringComparison.Ordinal)));
    }
}
