using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Skalda.Core.Assets;

/// <summary>Metadata for one fixed-size chunk of a content-addressed asset.</summary>
public sealed record AssetChunkEntry(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("offset")] long Offset,
    [property: JsonPropertyName("length")] int Length,
    [property: JsonPropertyName("sha256")] string Sha256);

/// <summary>
/// Chunk manifest stored alongside an asset (<c>assets/ab/&lt;hash&gt;.chunks.json</c>),
/// enabling chunk-level verification and future direct P2P block exchange.
/// </summary>
public sealed record AssetChunkManifest(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("assetHash")] string AssetHash,
    [property: JsonPropertyName("totalSize")] long TotalSize,
    [property: JsonPropertyName("chunkSize")] int ChunkSize,
    [property: JsonPropertyName("chunks")] IReadOnlyList<AssetChunkEntry> Chunks,
    [property: JsonPropertyName("indexedAtMs")] long IndexedAtMs);

/// <summary>Splits assets into fixed-size chunks with SHA-256 checksums and reads/verifies individual chunks.</summary>
public static class AssetChunker
{
    public const int ManifestVersion = 1;
    /// <summary>256 KiB fixed chunk size.</summary>
    public const int DefaultChunkSize = 256 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string GetManifestPath(string assetsDir, string assetHash) =>
        Path.Combine(assetsDir, assetHash[..2], assetHash + ".chunks.json");

    /// <summary>Computes a chunk manifest for <paramref name="assetFilePath"/> using fixed <paramref name="chunkSize"/> blocks.</summary>
    public static AssetChunkManifest BuildManifest(string assetFilePath, string assetHash, long indexedAtMs, int chunkSize = DefaultChunkSize)
    {
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize), "Chunk size must be positive.");
        using var fs = new FileStream(assetFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var chunks = new List<AssetChunkEntry>();
        var buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            long offset = 0;
            var index = 0;
            while (true)
            {
                var read = ReadExactOrEof(fs, buffer, chunkSize);
                if (read == 0) break;
                var hash = Convert.ToHexStringLower(SHA256.HashData(buffer.AsSpan(0, read)));
                chunks.Add(new AssetChunkEntry(index++, offset, read, hash));
                offset += read;
            }
            return new AssetChunkManifest(ManifestVersion, assetHash, fs.Length, chunkSize, chunks, indexedAtMs);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static void WriteManifestAtomic(string manifestPath, AssetChunkManifest manifest)
    {
        var dir = Path.GetDirectoryName(manifestPath)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".chunks-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(manifest, JsonOptions));
            File.Move(tmp, manifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    public static AssetChunkManifest? ReadManifest(string manifestPath)
    {
        if (!File.Exists(manifestPath)) return null;
        try
        {
            var m = JsonSerializer.Deserialize<AssetChunkManifest>(File.ReadAllText(manifestPath), JsonOptions);
            return m is { Version: <= ManifestVersion, Chunks: not null } ? m : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads one chunk from <paramref name="assetFilePath"/> and optionally verifies its SHA-256 against <paramref name="manifest"/>.</summary>
    public static byte[] ReadChunk(string assetFilePath, AssetChunkManifest manifest, int chunkIndex, bool verifyHash = true)
    {
        if (chunkIndex < 0 || chunkIndex >= manifest.Chunks.Count)
            throw new ArgumentOutOfRangeException(nameof(chunkIndex));
        var entry = manifest.Chunks[chunkIndex];
        using var fs = new FileStream(assetFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        fs.Seek(entry.Offset, SeekOrigin.Begin);
        var data = new byte[entry.Length];
        var total = ReadExactOrEof(fs, data, entry.Length);
        if (total != entry.Length)
            throw new InvalidDataException($"Asset truncated while reading chunk {chunkIndex}: expected {entry.Length} bytes, got {total}.");
        if (verifyHash)
        {
            var actual = Convert.ToHexStringLower(SHA256.HashData(data));
            if (!string.Equals(actual, entry.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException($"Chunk {chunkIndex} SHA-256 mismatch for asset {manifest.AssetHash}.");
        }
        return data;
    }

    /// <summary>Verifies file length and every chunk SHA-256 against <paramref name="manifest"/>.</summary>
    public static bool VerifyAsset(string assetFilePath, AssetChunkManifest manifest)
    {
        if (!File.Exists(assetFilePath)) return false;
        var info = new FileInfo(assetFilePath);
        if (info.Length != manifest.TotalSize) return false;
        try
        {
            for (var i = 0; i < manifest.Chunks.Count; i++)
                ReadChunk(assetFilePath, manifest, i, verifyHash: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return false;
        }
    }

    private static int ReadExactOrEof(Stream s, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var n = s.Read(buffer, total, count - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
