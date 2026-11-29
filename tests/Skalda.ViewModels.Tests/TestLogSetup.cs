using System.Runtime.CompilerServices;
using Skalda.Core.Diagnostics;

namespace Skalda.ViewModels.Tests;

internal static class TestLogSetup
{
    /// <summary>Tests never write into %LOCALAPPDATA%\Skalda: the log goes to a temp folder.</summary>
    [ModuleInitializer]
    internal static void RedirectLog() =>
        Log.Directory = Path.Combine(Path.GetTempPath(), "skalda-vm-tests-logs", Environment.ProcessId.ToString());
}
