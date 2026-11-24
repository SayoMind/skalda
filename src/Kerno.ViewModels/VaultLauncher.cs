using Kerno.Core;
using Kerno.Core.Localization;
using Kerno.Core.Editing;
using Kerno.Core.Model;
using Kerno.Core.Storage;

namespace Kerno.ViewModels;

/// <summary>Chooses and opens the vault at startup, and seeds a brand-new vault with a welcome page.</summary>
public static class VaultLauncher
{
    /// <summary>--vault, else the last vault (if it still exists), else the default vault in Documents.</summary>
    public static string ChooseVaultPath(LaunchOptions options, AppSettings settings, string? defaultPath = null)
    {
        if (!string.IsNullOrWhiteSpace(options.VaultPath)) return Path.GetFullPath(options.VaultPath);
        if (settings.LastVault is { } last && Vault.Exists(last)) return last;
        return defaultPath ?? Vault.DefaultPath;
    }

    /// <summary>
    /// Opens (or creates) the vault and records it in the settings' recent list. A new vault gets the welcome page and, with
    /// <paramref name="seedDemo"/>, the "Kerno examples" section.
    /// </summary>
    public static Workspace Open(string path, AppSettings settings, IClock? clock = null, bool seedDemo = false)
    {
        var isNew = !Vault.Exists(path);
        var ws = isNew ? Workspace.Create(path, DefaultName(path), clock) : Workspace.Open(path, clock);
        if (isNew)
        {
            SeedWelcome(ws);
            if (seedDemo)
            {
                try { Kerno.Core.Content.DemoContent.Create(ws, ws.CreateEditor()); }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
                {
                    Kerno.Core.Diagnostics.Log.Error("Creating the example pages failed", ex);
                }
            }
        }
        settings.RememberVault(path);
        return ws;
    }

    private static string DefaultName(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))) is { Length: > 0 } n ? n : "Kerno";

    /// <summary>Adds a "Getting started" page. Not undoable (it is not part of the user's history).</summary>
    public static string SeedWelcome(Workspace ws)
    {
        var editor = ws.CreateEditor();
        var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), L.T("welcome.page"), "👋");
        var id = page.Block.Id;
        var keys = Kerno.Core.Ordering.FractionalIndex.Sequence(null, null, 6);
        var ops = new List<Operation>
        {
            page,
            Ops.Paragraph(id, keys[0], L.T("welcome.intro")),
            Ops.CreateBlock(BlockTypes.Heading2, id, keys[1], RichText.Plain(L.T("welcome.try"))),
            Ops.CreateBlock(BlockTypes.Todo, id, keys[2], RichText.Plain(L.T("welcome.todo1"))),
            Ops.CreateBlock(BlockTypes.Todo, id, keys[3], RichText.Plain(L.T("welcome.todo2"))),
            Ops.CreateBlock(BlockTypes.Todo, id, keys[4], RichText.Plain(L.T("welcome.todo3"))),
        };
        var child = Ops.CreatePage(id, keys[5], L.T("welcome.ideas"), "💡");
        ops.Add(child);
        editor.Commit(ops);
        return id;
    }
}
