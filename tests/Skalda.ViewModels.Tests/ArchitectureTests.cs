using System.Reflection;

namespace Skalda.ViewModels.Tests;

/// <summary>View models stay platform-neutral so they can be unit-tested and reused by other front ends.</summary>
public class ArchitectureTests
{
    private static readonly Assembly ViewModels = typeof(MainViewModel).Assembly;

    [Fact]
    public void ViewModels_DoNotReference_WindowsSpecificAssemblies()
    {
        var forbidden = new[] { "Microsoft.WinUI", "Microsoft.UI", "Microsoft.Windows", "WinRT", "Windows.", "PresentationFramework", "System.Windows" };
        var offenders = ViewModels.GetReferencedAssemblies().Select(a => a.Name ?? "")
            .Where(r => forbidden.Any(f => r.StartsWith(f, StringComparison.OrdinalIgnoreCase))).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void ViewModels_TargetPlainNet()
    {
        var tfm = ViewModels.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName;
        Assert.NotNull(tfm);
        Assert.DoesNotContain("windows", tfm, StringComparison.OrdinalIgnoreCase);
    }
}
