using Skalda.Core;
using Skalda.Core.Localization;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Storage;
using Skalda.Core.Storage.Smb;

namespace Skalda.ViewModels;

/// <summary>Chooses and opens the vault at startup, and seeds a brand-new vault with a welcome page.</summary>
public static class VaultLauncher
{
    /// <summary>--vault, else the last vault (if it still exists or has an SMB offline cache), else the default vault in Documents.</summary>
    public static string ChooseVaultPath(LaunchOptions options, AppSettings settings, string? defaultPath = null)
    {
        if (!string.IsNullOrWhiteSpace(options.VaultPath)) return StoragePathHelper.Normalize(options.VaultPath);
        if (settings.LastVault is { } last && (Vault.Exists(last) || HasSmbCache(last, settings))) return last;
        return defaultPath ?? Vault.DefaultPath;
    }

    private static bool HasSmbCache(string path, AppSettings settings)
    {
        if (settings.FindSmbVault(path) is null && !StoragePathHelper.IsNetworkOrUncPath(path)) return false;
        var cache = SmbCacheLayout.GetCacheDirectory(path);
        return File.Exists(Path.Combine(cache, Vault.InfoFileName)) && File.Exists(Path.Combine(cache, Vault.DbFileName));
    }

    /// <summary>
    /// Opens (or creates) the vault (local disk or SMB network share) and records it in settings.
    /// A new vault gets the welcome page and, with <paramref name="seedDemo"/>, the "Skalda examples" section.
    /// </summary>
    public static Workspace Open(string path, AppSettings settings, IClock? clock = null, bool seedDemo = false, ISmbSessionConnector? smbConnector = null)
    {
        var binding = settings.FindSmbVault(path);
        var isSmb = binding is not null || (smbConnector?.IsNetworkPath(path) ?? StoragePathHelper.IsNetworkOrUncPath(path));

        IWorkspaceStorageProvider provider = isSmb
            ? new SmbNetworkStorageProvider(
                path,
                smbConnector,
                binding?.CredentialMode ?? SmbCredentialMode.CurrentSession,
                binding?.Username,
                clock: clock)
            : new LocalDiskStorageProvider(path, clock);

        var isNew = !provider.VaultExists();
        var ws = isNew
            ? Workspace.Create(provider, DefaultName(path), clock)
            : Workspace.Open(provider, clock);
        if (isNew)
        {
            SeedWelcome(ws);
            if (seedDemo)
            {
                try { Skalda.Core.Content.DemoContent.Create(ws, ws.CreateEditor()); }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
                {
                    Skalda.Core.Diagnostics.Log.Error("Creating the example pages failed", ex);
                }
            }
        }
        settings.RememberVault(path);
        return ws;
    }

    private static string DefaultName(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(StoragePathHelper.Normalize(path))) is { Length: > 0 } n ? n : "Skalda";

    /// <summary>Adds a "Getting started" page with the flagship Concept A cover if not already present. Not undoable (not part of history).</summary>
    public static string SeedWelcome(Workspace ws)
    {
        var welcomeTitle = L.T("welcome.page");
        var existingRoot = ws.Blocks.GetPageTree()
            .FirstOrDefault(p => p.ParentPageId is null && string.Equals(p.Title, welcomeTitle, StringComparison.OrdinalIgnoreCase));
        if (existingRoot is not null)
            return existingRoot.Id;

        var editor = ws.CreateEditor();
        var basePage = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), welcomeTitle, "👋");
        var page = basePage with { Meta = (basePage.Meta ?? PageMeta.Default) with { Cover = Skalda.Core.Theming.ConceptACovers.DefaultWelcomeCoverId } };
        var id = page.Block.Id;
        var keys = Skalda.Core.Ordering.FractionalIndex.Sequence(null, null, 6);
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
