using System.Security.Cryptography;
using System.Text;
using Skalda.Core.Assets;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Storage;
using Skalda.Core.Storage.Smb;

namespace Skalda.Core.Tests.Storage;

public class StorageProviderTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-storage-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void LocalDisk_Assets_BuildChunkManifests_VerifyAndDetectTampering()
    {
        var root = TempDir();
        try
        {
            using var ws = Workspace.Create(root, "LocalChunkTest");
            Assert.IsType<LocalDiskStorageProvider>(ws.Vault.StorageProvider);
            Assert.True(ws.Vault.StorageProvider.SupportsTableAttachmentTransfer);

            // > 2 chunks at DefaultChunkSize (256 KiB): 600 KiB deterministic payload.
            var payload = new byte[600 * 1024];
            new Random(42).NextBytes(payload);
            var asset = ws.Assets.Import(new MemoryStream(payload), "large-diagram.bin", "application/octet-stream");

            var manifest = ws.Assets.GetChunkManifest(asset.Hash);
            Assert.NotNull(manifest);
            Assert.Equal(3, manifest!.Chunks.Count);
            Assert.Equal(payload.Length, manifest.TotalSize);
            Assert.Equal(AssetChunker.DefaultChunkSize, manifest.ChunkSize);

            var assetPath = ws.Assets.GetPath(asset);
            Assert.True(AssetChunker.VerifyAsset(assetPath, manifest));

            var chunk1 = AssetChunker.ReadChunk(assetPath, manifest, 1, verifyHash: true);
            Assert.Equal(AssetChunker.DefaultChunkSize, chunk1.Length);
            Assert.Equal(payload.AsSpan(AssetChunker.DefaultChunkSize, chunk1.Length).ToArray(), chunk1);

            // Bit-flip corruption inside chunk 1 must be caught.
            using (var fs = new FileStream(assetPath, FileMode.Open, FileAccess.ReadWrite))
            {
                fs.Seek(AssetChunker.DefaultChunkSize + 10, SeekOrigin.Begin);
                var b = (byte)(fs.ReadByte() ^ 0xFF);
                fs.Seek(AssetChunker.DefaultChunkSize + 10, SeekOrigin.Begin);
                fs.WriteByte(b);
            }

            Assert.Throws<InvalidDataException>(() => AssetChunker.ReadChunk(assetPath, manifest, 1, verifyHash: true));
            Assert.False(AssetChunker.VerifyAsset(assetPath, manifest));
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void DistributedLock_EnforcesConcurrency_Heartbeat_AndTtlTakeover()
    {
        var share = TempDir();
        try
        {
            var clock = new FakeClock();
            var channel = new FileSystemRemoteVaultChannel(share);
            var lockA = new DistributedVaultLock(channel, clock, ownerId: "owner-A", machine: "PC-A", user: "alice", ttl: TimeSpan.FromSeconds(30));
            var lockB = new DistributedVaultLock(channel, clock, ownerId: "owner-B", machine: "PC-B", user: "bob", ttl: TimeSpan.FromSeconds(30));

            lockA.Acquire();
            Assert.True(lockA.IsHeld);

            var conflict = Assert.Throws<SmbLockException>(() => lockB.Acquire());
            Assert.Equal("alice", conflict.Holder?.User);

            // Renew within TTL keeps ownership.
            clock.Advance(TimeSpan.FromSeconds(20));
            var renewed = lockA.RenewHeartbeat();
            Assert.Equal(LockHeartbeatStatus.Renewed, renewed.Status);

            // Before TTL elapses from the renewed heartbeat, B is still blocked.
            clock.Advance(TimeSpan.FromSeconds(20));
            Assert.Throws<SmbLockException>(() => lockB.Acquire());

            // Advance past TTL: B safely breaks stale lock and takes ownership; A detects loss on next heartbeat.
            clock.Advance(TimeSpan.FromSeconds(15));
            lockB.Acquire();
            Assert.True(lockB.IsHeld);

            var lost = lockA.RenewHeartbeat();
            Assert.Equal(LockHeartbeatStatus.LostToOther, lost.Status);
            Assert.False(lockA.IsHeld);

            lockB.Release();
            Assert.False(channel.FileExists(DistributedVaultLock.LockFileName));
        }
        finally { TryDelete(share); }
    }

    [Fact]
    public void SmbProvider_RunsSqliteInLocalCache_SyncsAtomically_AndSurvivesNetworkDrop()
    {
        var share = TempDir();
        var cacheBase = TempDir();
        try
        {
            var inner = new FileSystemRemoteVaultChannel(share);
            var channel = new ToggleableFaultChannel(inner);
            var clock = new FakeClock();

            var provider1 = new SmbNetworkStorageProvider(
                share,
                baseCacheRoot: cacheBase,
                channel: channel,
                clock: clock,
                lockOwnerId: "node-1");

            using (var ws = Workspace.Create(provider1, "Team Vault", clock))
            {
                Assert.False(ws.Vault.StorageProvider.SupportsTableAttachmentTransfer);
                // Active SQLite connection must point inside %LOCALAPPDATA%/cache, never directly to the SMB folder.
                Assert.StartsWith(provider1.LocalWorkingRoot, ws.Vault.Root, StringComparison.OrdinalIgnoreCase);
                Assert.NotEqual(share, ws.Vault.Root);

                var ed = ws.CreateEditor();
                var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Shared Architecture Spec");
                ed.Commit(page);
                ws.Assets.Import(new MemoryStream(Encoding.UTF8.GetBytes("binary asset over smb")), "spec.txt", "text/plain");
                ws.Vault.StorageProvider.FlushAndSync(ws.Vault.Connection);
            }

            Assert.True(File.Exists(Path.Combine(share, Vault.InfoFileName)));
            Assert.True(File.Exists(Path.Combine(share, Vault.DbFileName)));
            Assert.False(channel.FileExists(DistributedVaultLock.LockFileName));

            // Simulate network drop and reopen purely from local cache -> non-blocking OfflineCache mode.
            channel.IsOffline = true;
            var offlineProvider = new SmbNetworkStorageProvider(
                share,
                baseCacheRoot: cacheBase,
                channel: channel,
                clock: clock,
                lockOwnerId: "node-2");

            using (var ws = Workspace.Open(offlineProvider, clock))
            {
                Assert.Equal(StorageSyncState.OfflineCache, ws.Vault.StorageProvider.Status.SyncState);

                var ed = ws.CreateEditor();
                ed.Commit(Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Written Offline"));
                ws.Vault.StorageProvider.FlushAndSync(ws.Vault.Connection);
                Assert.Equal(StorageSyncState.OfflineCache, ws.Vault.StorageProvider.Status.SyncState);

                // Restore network -> Heartbeat automatically resynchronizes DB back to SMB.
                channel.IsOffline = false;
                ws.Vault.StorageProvider.Heartbeat();
                Assert.Equal(StorageSyncState.Synced, ws.Vault.StorageProvider.Status.SyncState);
            }

            // Reopen cleanly from SMB and verify both pages persisted atomically on the share.
            var verifyProvider = new SmbNetworkStorageProvider(
                share,
                baseCacheRoot: TempDir(),
                clock: clock,
                lockOwnerId: "node-3");
            try
            {
                using var verifyWs = Workspace.Open(verifyProvider, clock);
                var titles = verifyWs.Blocks.GetChildren(null).Where(b => b.IsPageLike).Select(b => verifyWs.Blocks.GetTitle(b.Id)).ToList();
                Assert.Contains("Shared Architecture Spec", titles);
                Assert.Contains("Written Offline", titles);
            }
            finally
            {
                TryDelete(verifyProvider.LocalWorkingRoot);
            }
        }
        finally
        {
            TryDelete(share);
            TryDelete(cacheBase);
        }
    }

    [Fact]
    public void SmbProvider_ConflictWhenRemoteUpdatedWhileOffline_PreservesBackupAndFlagsConflict()
    {
        var share = TempDir();
        var cacheA = TempDir();
        var cacheB = TempDir();
        try
        {
            var clock = new FakeClock();
            var inner = new FileSystemRemoteVaultChannel(share);
            var chanA = new ToggleableFaultChannel(inner);

            // Node A creates initial vault, then goes offline cleanly or simulates unmerged offline edit.
            var provA = new SmbNetworkStorageProvider(share, baseCacheRoot: cacheA, channel: chanA, clock: clock, lockOwnerId: "A");
            using (var wsA = Workspace.Create(provA, "Shared", clock))
            {
                var ed = wsA.CreateEditor();
                ed.Commit(Ops.CreatePage(null, wsA.Blocks.KeyAtEnd(null), "Initial Page"));
            }

            // Node B opens and commits a newer version to SMB.
            clock.Advance(TimeSpan.FromSeconds(5));
            var provB = new SmbNetworkStorageProvider(share, baseCacheRoot: cacheB, clock: clock, lockOwnerId: "B");
            using (var wsB = Workspace.Open(provB, clock))
            {
                var ed = wsB.CreateEditor();
                ed.Commit(Ops.CreatePage(null, wsB.Blocks.KeyAtEnd(null), "Remote Newer Edit"));
            }

            // Node A makes an offline edit (mark cacheA as dirty while remote also moved forward), then reconnects.
            chanA.IsOffline = true;
            var provAOffline = new SmbNetworkStorageProvider(share, baseCacheRoot: cacheA, channel: chanA, clock: clock, lockOwnerId: "A2");
            using (var wsA2 = Workspace.Open(provAOffline, clock))
            {
                var ed = wsA2.CreateEditor();
                ed.Commit(Ops.CreatePage(null, wsA2.Blocks.KeyAtEnd(null), "Local Offline Conflict Edit"));
                wsA2.Vault.StorageProvider.FlushAndSync(wsA2.Vault.Connection);
            }

            chanA.IsOffline = false;
            clock.Advance(TimeSpan.FromSeconds(5));
            var provAReconnect = new SmbNetworkStorageProvider(share, baseCacheRoot: cacheA, channel: chanA, clock: clock, lockOwnerId: "A3");
            using (var wsA3 = Workspace.Open(provAReconnect, clock))
            {
                Assert.Equal(StorageSyncState.Conflict, wsA3.Vault.StorageProvider.Status.SyncState);
                var conflictFiles = Directory.GetFiles(provAReconnect.LocalWorkingRoot, "skalda.remote-conflict-*.db");
                Assert.NotEmpty(conflictFiles);
            }
        }
        finally
        {
            TryDelete(share);
            TryDelete(cacheA);
            TryDelete(cacheB);
        }
    }

    [Fact]
    public async Task StorageMigrationService_MigratesBetweenLocalAndSmbWithProgressAndIntegrity()
    {
        var localDir = TempDir();
        var smbShare = TempDir();
        var cacheBase = TempDir();
        try
        {
            using (var localWs = Workspace.Create(localDir, "MigrateSource"))
            {
                var ed = localWs.CreateEditor();
                var p = Ops.CreatePage(null, localWs.Blocks.KeyAtEnd(null), "Migrated Note");
                ed.Commit(p);
                ed.Commit(Ops.Paragraph(p.Block.Id, localWs.Blocks.KeyAtEnd(p.Block.Id), "Paragraph surviving migration"));
                localWs.Assets.Import(new MemoryStream("asset-data"u8.ToArray()), "note.txt", "text/plain");

                var probe = await StorageMigrationService.ProbeTargetAsync(smbShare);
                Assert.True(probe.Reachable);
                Assert.True(probe.CanRead);
                Assert.True(probe.CanWrite);
                Assert.False(probe.VaultExists);

                var phases = new List<string>();
                var progress = new SyncProgress<StorageTransferProgress>(tp => phases.Add(tp.PhaseKey));
                var result = await StorageMigrationService.MigrateWorkspaceAsync(
                    localWs,
                    smbShare,
                    StorageLocationKind.SmbNetwork,
                    smbBaseCacheRoot: cacheBase,
                    progress: progress);

                Assert.Equal(StorageLocationKind.SmbNetwork, result.TargetKind);
                Assert.True(result.CopiedAssets >= 1);
                Assert.Contains("sto.mig.phaseCheckpoint", phases);
                Assert.Contains("sto.mig.phaseDatabase", phases);
                Assert.Contains("sto.mig.phaseVerify", phases);
            }

            var verifySmb = new SmbNetworkStorageProvider(smbShare, baseCacheRoot: cacheBase);
            using var migrated = Workspace.Open(verifySmb);
            Assert.Contains("Migrated Note", migrated.Blocks.GetPageTree().Select(x => x.Title));
            Assert.Single(migrated.Assets.List());
        }
        finally
        {
            TryDelete(localDir);
            TryDelete(smbShare);
            TryDelete(cacheBase);
        }
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private sealed class ToggleableFaultChannel(IRemoteVaultChannel inner) : IRemoteVaultChannel
    {
        public bool IsOffline { get; set; }
        public string RemoteRoot => inner.RemoteRoot;

        private void EnsureOnline()
        {
            if (IsOffline) throw new IOException("Simulated SMB network drop (ERROR_BAD_NETPATH).");
        }

        public bool DirectoryExists(string relativeDir = "") { EnsureOnline(); return inner.DirectoryExists(relativeDir); }
        public void CreateDirectory(string relativeDir = "") { EnsureOnline(); inner.CreateDirectory(relativeDir); }
        public bool FileExists(string relativePath) { EnsureOnline(); return inner.FileExists(relativePath); }
        public long? FileLength(string relativePath) { EnsureOnline(); return inner.FileLength(relativePath); }
        public byte[] ReadAllBytes(string relativePath) { EnsureOnline(); return inner.ReadAllBytes(relativePath); }
        public string ReadAllText(string relativePath) { EnsureOnline(); return inner.ReadAllText(relativePath); }
        public bool TryCreateNewFile(string relativePath, byte[] data) { EnsureOnline(); return inner.TryCreateNewFile(relativePath, data); }
        public void WriteTempAndReplace(string relativePath, byte[] data) { EnsureOnline(); inner.WriteTempAndReplace(relativePath, data); }
        public void CopyFromLocalAtomic(string localSourcePath, string remoteRelativePath) { EnsureOnline(); inner.CopyFromLocalAtomic(localSourcePath, remoteRelativePath); }
        public void CopyToLocalAtomic(string remoteRelativePath, string localDestinationPath) { EnsureOnline(); inner.CopyToLocalAtomic(remoteRelativePath, localDestinationPath); }
        public void DeleteFile(string relativePath) { EnsureOnline(); inner.DeleteFile(relativePath); }
        public IReadOnlyList<RemoteFileEntry> ListFiles(string relativeDir, bool recursive = true) { EnsureOnline(); return inner.ListFiles(relativeDir, recursive); }
        public SmbAccessProbeResult ProbeReadWrite() => IsOffline
            ? new SmbAccessProbeResult(false, false, false, false, false, null, "Offline", null)
            : inner.ProbeReadWrite();
    }
}
