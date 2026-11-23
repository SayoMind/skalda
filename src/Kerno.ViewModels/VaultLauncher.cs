using Kerno.Core;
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

    /// <summary>Opens (or creates) the vault and records it in the settings' recent list.</summary>
    public static Workspace Open(string path, AppSettings settings, IClock? clock = null)
    {
        var isNew = !Vault.Exists(path);
        var ws = isNew ? Workspace.Create(path, DefaultName(path), clock) : Workspace.Open(path, clock);
        if (isNew) SeedWelcome(ws);
        settings.RememberVault(path);
        return ws;
    }

    private static string DefaultName(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))) is { Length: > 0 } n ? n : "Kerno";

    /// <summary>Adds a "Getting started" page. Not undoable (it is not part of the user's history).</summary>
    public static string SeedWelcome(Workspace ws)
    {
        var editor = ws.CreateEditor();
        var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Getting started", "👋");
        var id = page.Block.Id;
        var keys = Kerno.Core.Ordering.FractionalIndex.Sequence(null, null, 6);
        var ops = new List<Operation>
        {
            page,
            Ops.Paragraph(id, keys[0], "Welcome to Kerno — your notes live in this folder, fully offline."),
            Ops.CreateBlock(BlockTypes.Heading2, id, keys[1], RichText.Plain("Try this")),
            Ops.CreateBlock(BlockTypes.Todo, id, keys[2], RichText.Plain("Create a page with the + next to Pages")),
            Ops.CreateBlock(BlockTypes.Todo, id, keys[3], RichText.Plain("Search everything with Ctrl+P")),
            Ops.CreateBlock(BlockTypes.Todo, id, keys[4], RichText.Plain("Drag pages in the sidebar to reorder or nest them")),
        };
        var child = Ops.CreatePage(id, keys[5], "Ideas", "💡");
        ops.Add(child);
        editor.Commit(ops);
        return id;
    }
}
