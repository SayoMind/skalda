using System.Security.Cryptography;
using Skalda.Core.Assets;

namespace Skalda.Core.P2P;

/// <summary>
/// Content-addressed P2P asset chunk transfer with strict SHA-256 verification per chunk and
/// per assembled file, path-traversal protection, and local AssetStore deduplication.
/// </summary>
public sealed class P2PChunkSyncService
{
    public const int MaxChunkPayloadBytes = 512 * 1024;
    private readonly AssetStore _assets;
    private readonly string _assetsDir;

    public P2PChunkSyncService(AssetStore assets, string assetsDir)
    {
        _assets = assets;
        _assetsDir = assetsDir;
    }

    public event Action<AssetTransferProgress>? ProgressChanged;

    public static bool IsValidSha256Hex(string? hash)
    {
        if (string.IsNullOrEmpty(hash) || hash.Length != 64) return false;
        foreach (var ch in hash)
        {
            var isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
            if (!isHex) return false;
        }
        return true;
    }

    public bool HasLocalAsset(string assetHash)
    {
        if (!IsValidSha256Hex(assetHash)) return false;
        var asset = _assets.Get(assetHash);
        return asset is not null && File.Exists(_assets.GetPath(asset));
    }

    public ChunkManifestResponsePayload HandleManifestRequest(ChunkManifestRequestPayload req)
    {
        if (!IsValidSha256Hex(req.AssetHash))
            return new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);

        var asset = _assets.Get(req.AssetHash);
        if (asset is null)
            return new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);

        var path = _assets.GetPath(asset);
        if (!File.Exists(path))
            return new ChunkManifestResponsePayload(req.AssetHash, false, null, null, null, null);

        var manifest = _assets.GetChunkManifest(req.AssetHash)
            ?? AssetChunker.BuildManifest(path, req.AssetHash, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        return new ChunkManifestResponsePayload(req.AssetHash, true, manifest, asset.Ext, asset.Mime, asset.OriginalName);
    }

    public ChunkDataResponsePayload HandleChunkDataRequest(ChunkDataRequestPayload req)
    {
        if (!IsValidSha256Hex(req.AssetHash) || req.ChunkIndex < 0)
            return new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);

        var asset = _assets.Get(req.AssetHash);
        if (asset is null)
            return new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);

        try
        {
            var bytes = _assets.ReadChunk(req.AssetHash, req.ChunkIndex, verifyHash: true);
            if (bytes.Length == 0 || bytes.Length > MaxChunkPayloadBytes)
                return new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);

            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            return new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, true, Convert.ToBase64String(bytes), sha);
        }
        catch
        {
            return new ChunkDataResponsePayload(req.AssetHash, req.ChunkIndex, false, null, null);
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

        var existing = _assets.Get(assetHash);
        if (existing is not null && File.Exists(_assets.GetPath(existing)))
            return existing;

        var manifestResp = await fetchManifest(new ChunkManifestRequestPayload(assetHash), ct).ConfigureAwait(false);
        if (!manifestResp.Found || manifestResp.Manifest is null)
            return null;

        var manifest = manifestResp.Manifest;
        var fileName = Path.GetFileName(manifestResp.OriginalName ?? $"{assetHash}.{manifestResp.Ext ?? "bin"}");
        var totalChunks = manifest.Chunks.Count;

        ProgressChanged?.Invoke(new AssetTransferProgress(assetHash, fileName, 0, totalChunks, manifest.TotalSize, false));

        Directory.CreateDirectory(_assetsDir);
        var tempFile = Path.Combine(_assetsDir, $".p2p-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                for (var i = 0; i < totalChunks; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var expected = manifest.Chunks[i];
                    var chunkResp = await fetchChunk(new ChunkDataRequestPayload(assetHash, i), ct).ConfigureAwait(false);
                    if (!chunkResp.Found || string.IsNullOrEmpty(chunkResp.DataBase64))
                        throw new InvalidDataException($"Missing chunk {i} for asset {assetHash}.");

                    var data = Convert.FromBase64String(chunkResp.DataBase64);
                    if (data.Length > MaxChunkPayloadBytes || data.Length != expected.Length)
                        throw new InvalidDataException($"Invalid chunk {i} length for asset {assetHash}.");

                    var actualSha = Convert.ToHexStringLower(SHA256.HashData(data));
                    if (!string.Equals(actualSha, expected.Sha256, StringComparison.Ordinal))
                        throw new InvalidDataException($"SHA-256 mismatch on chunk {i} for asset {assetHash}.");

                    await fs.WriteAsync(data, ct).ConfigureAwait(false);
                    ProgressChanged?.Invoke(new AssetTransferProgress(assetHash, fileName, i + 1, totalChunks, manifest.TotalSize, false));
                }

                await fs.FlushAsync(ct).ConfigureAwait(false);
                fs.Position = 0;
                var fullHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
                if (!string.Equals(fullHash, assetHash, StringComparison.Ordinal))
                    throw new InvalidDataException($"Final SHA-256 mismatch for asset {assetHash}.");

                fs.Position = 0;
                var imported = _assets.Import(fs, fileName, manifestResp.Mime);
                ProgressChanged?.Invoke(new AssetTransferProgress(assetHash, fileName, totalChunks, totalChunks, manifest.TotalSize, true));
                return imported;
            }
        }
        catch (Exception ex)
        {
            ProgressChanged?.Invoke(new AssetTransferProgress(assetHash, fileName, 0, totalChunks, manifest.TotalSize, false, ex.Message));
            throw;
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* ignore cleanup errors */ }
        }
    }
}
