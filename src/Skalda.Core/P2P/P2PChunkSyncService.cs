using System.Security.Cryptography;
using Skalda.Core.Assets;

namespace Skalda.Core.P2P;

/// <summary>
/// Content-addressed P2P asset chunk transfer with strict SHA-256 verification per chunk and
/// per assembled file, path-traversal protection, Android/Windows manifest parity, and thread-safe AssetStore access.
/// </summary>
public sealed class P2PChunkSyncService
{
    public const int MaxChunkPayloadBytes = 512 * 1024;
    public const long MaxAssetBytes = 128L * 1024 * 1024;
    public const int MaxChunkCount = 4096;
    private readonly AssetStore _assets;
    private readonly string _assetsDir;
    private readonly Func<Func<object?>, object?>? _storeThreadDispatcher;

    public P2PChunkSyncService(
        AssetStore assets,
        string assetsDir,
        Func<Func<object?>, object?>? storeThreadDispatcher = null)
    {
        _assets = assets;
        _assetsDir = assetsDir;
        _storeThreadDispatcher = storeThreadDispatcher;
    }

    public event Action<AssetTransferProgress>? ProgressChanged;

    private T OnStore<T>(Func<T> action)
    {
        if (_storeThreadDispatcher is not null)
            return (T)_storeThreadDispatcher(() => action())!;
        lock (_assets.SyncRoot)
            return action();
    }

    public static bool IsValidSha256Hex(string? hash)
    {
        if (string.IsNullOrEmpty(hash) || hash.Length != 64) return false;
        foreach (var ch in hash)
        {
            var isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
            if (!isHex) return false;
        }
        return true;
    }

    public const string EmptyFileSha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private static bool VerifyLocalFileIntegrity(Asset asset, string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var info = new FileInfo(path);
            if (info.Length != asset.Size) return false;
            using var fs = File.OpenRead(path);
            var actual = Convert.ToHexStringLower(SHA256.HashData(fs));
            return string.Equals(actual, asset.Hash, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public bool HasLocalAsset(string assetHash)
    {
        if (!IsValidSha256Hex(assetHash)) return false;
        var normalized = assetHash.ToLowerInvariant();
        return OnStore(() =>
        {
            var asset = _assets.Get(normalized);
            return asset is not null && VerifyLocalFileIntegrity(asset, _assets.GetPath(asset));
        });
    }

    public static string SanitizeExtension(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "bin";
        var trimmed = raw.Trim().TrimStart('.');
        if (trimmed.Length is < 1 or > 10) return "bin";
        foreach (var ch in trimmed)
        {
            var ok = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9');
            if (!ok) return "bin";
        }
        return trimmed.ToLowerInvariant();
    }

    public ChunkManifestResponsePayload HandleManifestRequest(ChunkManifestRequestPayload req)
    {
        if (!IsValidSha256Hex(req.AssetHash))
            return new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);

        var hash = req.AssetHash.ToLowerInvariant();
        var (asset, path, cachedManifest) = OnStore(() =>
        {
            var a = _assets.Get(hash);
            if (a is null) return ((Asset?)null, (string?)null, (AssetChunkManifest?)null);
            var p = _assets.GetPath(a);
            var m = File.Exists(p) ? _assets.GetChunkManifest(hash) : null;
            return (a, p, m);
        });

        if (asset is null || string.IsNullOrEmpty(path) || !File.Exists(path))
            return new ChunkManifestResponsePayload(hash, false, null, null, null, null);

        var manifest = cachedManifest
            ?? AssetChunker.BuildManifest(path, hash, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        return new ChunkManifestResponsePayload(hash, true, manifest, SanitizeExtension(asset.Ext), asset.Mime, Path.GetFileName(asset.OriginalName));
    }

    public ChunkDataResponsePayload HandleChunkDataRequest(ChunkDataRequestPayload req)
    {
        if (!IsValidSha256Hex(req.AssetHash) || req.ChunkIndex < 0)
            return new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);

        var hash = req.AssetHash.ToLowerInvariant();
        try
        {
            var bytes = OnStore(() =>
            {
                var asset = _assets.Get(hash);
                return asset is null ? [] : _assets.ReadChunk(hash, req.ChunkIndex, verifyHash: true);
            });
            if (bytes.Length == 0 || bytes.Length > MaxChunkPayloadBytes)
                return new ChunkDataResponsePayload(hash, req.ChunkIndex, false, null, null);

            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            return new ChunkDataResponsePayload(hash, req.ChunkIndex, true, Convert.ToBase64String(bytes), sha);
        }
        catch
        {
            return new ChunkDataResponsePayload(hash, req.ChunkIndex, false, null, null);
        }
    }

    /// <summary>
    /// Downloads an asset chunk-by-chunk using the provided remote RPC delegate,
    /// verifying every chunk SHA-256 and the final assembled file SHA-256 before importing into AssetStore.
    /// </summary>
    public async Task<Asset?> SyncAssetAsync(
        string assetHash,
        Func<ChunkManifestRequestPayload, CancellationToken, Task<ChunkManifestResponsePayload>> fetchManifest,
        Func<ChunkDataRequestPayload, CancellationToken, Task<ChunkDataResponsePayload>> fetchChunk,
        CancellationToken ct = default)
    {
        if (!IsValidSha256Hex(assetHash))
            throw new ArgumentException("Invalid SHA-256 asset hash.", nameof(assetHash));

        var hash = assetHash.ToLowerInvariant();
        var existing = OnStore(() =>
        {
            var a = _assets.Get(hash);
            return a is not null && VerifyLocalFileIntegrity(a, _assets.GetPath(a)) ? a : null;
        });
        if (existing is not null)
            return existing;

        var manifestResp = await fetchManifest(new ChunkManifestRequestPayload(hash), ct).ConfigureAwait(false);
        if (!manifestResp.Found || manifestResp.Manifest is null)
            return null;

        var manifest = manifestResp.Manifest;
        var totalChunks = manifest.Chunks.Count;
        if (manifest.TotalSize < 0 || manifest.TotalSize > MaxAssetBytes)
            throw new InvalidDataException($"Asset {hash} declared size {manifest.TotalSize} exceeds allowed limit ({MaxAssetBytes} bytes).");
        var isZeroByteAsset = manifest.TotalSize == 0 && totalChunks == 0
                              && string.Equals(hash, EmptyFileSha256, StringComparison.OrdinalIgnoreCase);
        if (!isZeroByteAsset && (totalChunks <= 0 || totalChunks > MaxChunkCount))
            throw new InvalidDataException($"Asset {hash} chunk count {totalChunks} exceeds allowed limit ({MaxChunkCount}).");

        long declaredChunkSum = 0;
        var hasDeclaredLengths = true;
        foreach (var c in manifest.Chunks)
        {
            if (c.Length < 0 || c.Length > MaxChunkPayloadBytes)
                throw new InvalidDataException($"Asset {hash} chunk {c.Index} length {c.Length} exceeds max chunk size.");
            if (c.Length == 0) hasDeclaredLengths = false;
            checked { declaredChunkSum += c.Length; }
            if (declaredChunkSum > MaxAssetBytes)
                throw new InvalidDataException($"Asset {hash} sum of chunk lengths exceeds allowed limit.");
        }
        if (hasDeclaredLengths && manifest.TotalSize > 0 && declaredChunkSum != manifest.TotalSize)
            throw new InvalidDataException($"Asset {hash} manifest TotalSize ({manifest.TotalSize}) does not match chunk length sum ({declaredChunkSum}).");

        var ext = SanitizeExtension(manifestResp.Ext ?? Path.GetExtension(manifestResp.OriginalName ?? ""));
        var rawName = Path.GetFileName(manifestResp.OriginalName ?? $"{hash}.{ext}");
        if (string.IsNullOrWhiteSpace(rawName)) rawName = $"{hash}.{ext}";
        var fileName = !string.IsNullOrEmpty(Path.GetExtension(rawName)) ? rawName : $"{rawName}.{ext}";

        ProgressChanged?.Invoke(new AssetTransferProgress(hash, fileName, 0, totalChunks, manifest.TotalSize, false));

        Directory.CreateDirectory(_assetsDir);
        var tempFile = Path.Combine(_assetsDir, $".p2p-{Guid.NewGuid():N}.tmp");
        try
        {
            long totalWritten = 0;
            using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                for (var i = 0; i < totalChunks; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var expected = manifest.Chunks[i];
                    var chunkResp = await fetchChunk(new ChunkDataRequestPayload(hash, i), ct).ConfigureAwait(false);
                    if (!chunkResp.Found || string.IsNullOrEmpty(chunkResp.DataBase64))
                        throw new InvalidDataException($"Missing chunk {i} for asset {hash}.");

                    var data = Convert.FromBase64String(chunkResp.DataBase64);
                    if (data.Length > MaxChunkPayloadBytes || (expected.Length > 0 && data.Length != expected.Length))
                        throw new InvalidDataException($"Invalid chunk {i} length for asset {hash}.");

                    totalWritten += data.Length;
                    if (totalWritten > MaxAssetBytes || (manifest.TotalSize > 0 && totalWritten > manifest.TotalSize))
                        throw new InvalidDataException($"Cumulative written bytes ({totalWritten}) exceed declared/max asset size for {hash}.");

                    var actualSha = Convert.ToHexStringLower(SHA256.HashData(data));
                    if (!string.Equals(actualSha, expected.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"SHA-256 mismatch on chunk {i} for asset {hash}.");

                    await fs.WriteAsync(data, ct).ConfigureAwait(false);
                    ProgressChanged?.Invoke(new AssetTransferProgress(hash, fileName, i + 1, totalChunks, manifest.TotalSize, false));
                }

                await fs.FlushAsync(ct).ConfigureAwait(false);
                fs.Position = 0;
                var fullHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
                if (!string.Equals(fullHash, hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Final SHA-256 mismatch for asset {hash}.");
            }

            var imported = OnStore(() =>
            {
                using var readFs = File.OpenRead(tempFile);
                return _assets.Import(readFs, fileName, manifestResp.Mime);
            });
            ProgressChanged?.Invoke(new AssetTransferProgress(hash, fileName, totalChunks, totalChunks, manifest.TotalSize, true));
            return imported;
        }
        catch (Exception ex)
        {
            ProgressChanged?.Invoke(new AssetTransferProgress(hash, fileName, 0, totalChunks, manifest.TotalSize, false, ex.Message));
            throw;
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* ignore cleanup errors */ }
        }
    }
}
