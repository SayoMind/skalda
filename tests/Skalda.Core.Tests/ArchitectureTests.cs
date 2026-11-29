using System.Reflection;
using Skalda.Core.Storage;

namespace Skalda.Core.Tests;

/// <summary>Guards the portability contract: Skalda.Core must stay free of Windows/WinUI dependencies.</summary>
public class ArchitectureTests
{
    private static readonly Assembly Core = typeof(SqliteCapabilities).Assembly;

    [Fact]
    public void Core_DoesNotReference_WindowsSpecificAssemblies()
    {
        var forbidden = new[] { "Microsoft.WinUI", "Microsoft.UI", "Microsoft.Windows", "WinRT", "Windows.", "PresentationFramework", "System.Windows" };
        var refs = Core.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();

        var offenders = refs.Where(r => forbidden.Any(f => r.StartsWith(f, StringComparison.OrdinalIgnoreCase))).ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Core_TargetsPlainNet_NotWindowsTfm()
    {
        var tfm = Core.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()?.FrameworkName;
        Assert.NotNull(tfm);
        Assert.StartsWith(".NETCoreApp", tfm);
        Assert.DoesNotContain("windows", tfm, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Core.GetCustomAttribute<System.Runtime.Versioning.TargetPlatformAttribute>());
    }
}
