using System.Runtime.CompilerServices;
using Kerno.Core.Diagnostics;

namespace Kerno.ViewModels.Tests;

internal static class TestLogSetup
{
    /// <summary>Tests never write into %LOCALAPPDATA%\Kerno: the log goes to a temp folder.</summary>
    [ModuleInitializer]
    internal static void RedirectLog() =>
        Log.Directory = Path.Combine(Path.GetTempPath(), "kerno-vm-tests-logs", Environment.ProcessId.ToString());
}
