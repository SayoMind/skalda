using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Databases.Transfer;
using Skalda.Core.Storage;
using Skalda.Core.Storage.Smb;
using Skalda.ViewModels;
using Skalda.ViewModels.Databases;
using Skalda.ViewModels.Storage;

namespace Skalda.ViewModels.Tests;

public class StorageAndTransferTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-vm-smb", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void LocalVault_AllowsTableAttachments_AndRoundTripsDatabaseThroughMainViewModel()
    {
        using var h = new Harness();
        Assert.False(h.Main.IsSmbVault);
        Assert.True(h.Main.CanTransferTableAttachments);

        var dbId = h.Main.CreateDatabase(null, ViewTypes.Table)!;
        var dbVm = new DatabaseViewModel(h.Main, dbId);
        Assert.Equal(dbId, dbVm.DatabaseId);

        var exportFile = Path.Combine(h.Root, "vm-export.skaldadb.zip");
        var exported = h.Main.ExportDatabase(dbId, exportFile, new DatabaseExportOptions(DatabaseExportFormat.SkaldaPackage, IncludeAttachments: true));
        Assert.NotNull(exported);
        Assert.True(File.Exists(exportFile));

        var preview = DatabaseTransferService.InspectImport(exportFile);
        var mappingVm = new DatabaseImportMappingViewModel(preview, h.Main.AllDatabases(), h.Main.CanTransferTableAttachments);
        Assert.True(mappingVm.CanIncludeAttachments);
        mappingVm.DatabaseTitle = "Imported From VM";

        var imported = h.Main.ExecuteDatabaseImport(preview, mappingVm.BuildOptions());
        Assert.NotNull(imported);
        Assert.Contains(h.Main.AllDatabases(), d => d.Id == imported!.DatabaseId && d.Label == "Imported From VM");
    }

    [Fact]
    public void SmbVault_BlocksTableAttachmentsInViewModel_AndReportsOfflineCacheStatus()
    {
        var share = TempDir();
        var cacheBase = TempDir();
        var root = TempDir();
        try
        {
            var chan = new MutableFaultChannel(new FileSystemRemoteVaultChannel(share));
            var provider = new SmbNetworkStorageProvider(share, baseCacheRoot: cacheBase, channel: chan);
            using var ws = Workspace.Create(provider, "TeamSMB");
            var store = new SettingsStore(Path.Combine(root, "settings.json"));
            var settings = store.Load();
            var dialogs = new FakeDialogs();
            var main = new MainViewModel(ws, settings, store, dialogs, new Skalda.Core.Localization.LocalizationService("en-US"));

            try
            {
                Assert.True(main.IsSmbVault);
                Assert.False(main.CanTransferTableAttachments);
                Assert.False(main.IsOfflineCache);

                // Mapping VM must coerce IncludeAttachments to false on SMB and provide localized explanation.
                var preview = new DatabaseImportPreview(
                    "dummy.skaldadb.zip",
                    DatabaseImportFormat.SkaldaPackage,
                    "Tasks",
                    [new DatabaseImportColumn(0, "Name", "Name", PropertyTypes.Title, ["A"], [])],
                    1,
                    AttachmentsCount: 2,
                    RiskyAttachmentNames: [],
                    Warnings: []);
                var mapVm = new DatabaseImportMappingViewModel(preview, [], main.CanTransferTableAttachments);
                Assert.False(mapVm.CanIncludeAttachments);
                Assert.False(mapVm.IncludeAttachments);
                mapVm.IncludeAttachments = true;
                Assert.False(mapVm.IncludeAttachments);
                Assert.False(string.IsNullOrWhiteSpace(mapVm.AttachmentBlockedHint));

                // Network drops -> Heartbeat puts SMB provider into non-blocking OfflineCache mode.
                chan.Offline = true;
                provider.Heartbeat();
                Assert.True(main.IsOfflineCache);
                Assert.Equal(main.LocGet("smb.badge.offline"), main.StorageIndicatorText);

                // Network returns -> Heartbeat recovers cleanly back to Synced.
                chan.Offline = false;
                provider.Heartbeat();
                Assert.False(main.IsOfflineCache);
                Assert.Equal(main.LocGet("smb.badge.synced"), main.StorageIndicatorText);
            }
            finally
            {
                main.Dispose();
            }
        }
        finally
        {
            TryDelete(share);
            TryDelete(cacheBase);
            TryDelete(root);
        }
    }

    [Fact]
    public async Task StorageWizardViewModel_ProbesTargetAndCreatesSmbVault()
    {
        using var h = new Harness();
        var targetShare = TempDir();
        try
        {
            var wiz = new StorageWizardViewModel(h.Main)
            {
                SelectedModeIndex = 0, // CreateSmb
                TargetPath = targetShare,
            };

            await wiz.TestAccessAsync();
            Assert.True(wiz.ProbeSucceeded);
            Assert.Null(wiz.ErrorMessage);

            var ok = await wiz.ExecuteAsync();
            Assert.True(ok);
            Assert.NotNull(wiz.CompletedResult);
            Assert.Equal(StorageLocationKind.SmbNetwork, wiz.CompletedResult!.TargetKind);
            Assert.True(Vault.Exists(targetShare));
        }
        finally { TryDelete(targetShare); }
    }

    private sealed class MutableFaultChannel(IRemoteVaultChannel inner) : IRemoteVaultChannel
    {
        public bool Offline { get; set; }
        public string RemoteRoot => inner.RemoteRoot;
        private void Check() { if (Offline) throw new IOException("Offline"); }
        public bool DirectoryExists(string relativeDir = "") { Check(); return inner.DirectoryExists(relativeDir); }
        public void CreateDirectory(string relativeDir = "") { Check(); inner.CreateDirectory(relativeDir); }
        public bool FileExists(string relativePath) { Check(); return inner.FileExists(relativePath); }
        public long? FileLength(string relativePath) { Check(); return inner.FileLength(relativePath); }
        public byte[] ReadAllBytes(string relativePath) { Check(); return inner.ReadAllBytes(relativePath); }
        public string ReadAllText(string relativePath) { Check(); return inner.ReadAllText(relativePath); }
        public bool TryCreateNewFile(string relativePath, byte[] data) { Check(); return inner.TryCreateNewFile(relativePath, data); }
        public void WriteTempAndReplace(string relativePath, byte[] data) { Check(); inner.WriteTempAndReplace(relativePath, data); }
        public void CopyFromLocalAtomic(string localSourcePath, string remoteRelativePath) { Check(); inner.CopyFromLocalAtomic(localSourcePath, remoteRelativePath); }
        public void CopyToLocalAtomic(string remoteRelativePath, string localDestinationPath) { Check(); inner.CopyToLocalAtomic(remoteRelativePath, localDestinationPath); }
        public void DeleteFile(string relativePath) { Check(); inner.DeleteFile(relativePath); }
        public IReadOnlyList<RemoteFileEntry> ListFiles(string relativeDir, bool recursive = true) { Check(); return inner.ListFiles(relativeDir, recursive); }
        public SmbAccessProbeResult ProbeReadWrite() => Offline ? new SmbAccessProbeResult(false, false, false, false, false, null, "Offline", null) : inner.ProbeReadWrite();
    }
}

internal static class MainVmLocExt
{
    public static string LocGet(this MainViewModel _, string key) => Skalda.Core.Localization.L.T(key);
}
