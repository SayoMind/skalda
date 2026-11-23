namespace Kerno.UI.WinUI;

/// <summary>Writes unhandled exceptions to %LOCALAPPDATA%\Kerno\logs for post-mortem diagnosis.</summary>
internal static class CrashLog
{
    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kerno", "logs");

    public static void Write(Exception ex)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var file = Path.Combine(Directory, $"crash-{DateTime.UtcNow:yyyyMMdd}.log");
            File.AppendAllText(file, $"[{DateTime.UtcNow:O}] {ex}\n\n");
        }
        catch (IOException)
        {
            // Logging must never take the app down; the original exception still propagates.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
