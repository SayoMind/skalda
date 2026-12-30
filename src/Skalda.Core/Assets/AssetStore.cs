using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Skalda.Core.History;
using Skalda.Core.Storage;

namespace Skalda.Core.Assets;

public sealed record Asset(string Hash, string Ext, string Mime, long Size, string OriginalName, long CreatedAt)
{
    /// <summary>The value stored in props/icon/cover fields to reference this asset.</summary>
    public string Reference => AssetStore.ReferencePrefix + Hash;
}

/// <summary>
/// Content-addressed file store: <c>assets/ab/abcdef…(sha256).ext</c>. Importing the same bytes twice stores
/// one file. Every stored asset is indexed in fixed-size SHA-256 chunks (<c>.chunks.json</c>) through the active
/// <see cref="IWorkspaceStorageProvider"/>. Unreferenced files are removed by <see cref="CollectGarbage"/>.
/// </summary>
public sealed partial class AssetStore
{
    public const string ReferencePrefix = "asset:";

    private static readonly Dictionary<string, string> MimeByExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ["png"] = "image/png", ["jpg"] = "image/jpeg", ["jpeg"] = "image/jpeg", ["gif"] = "image/gif",
        ["webp"] = "image/webp", ["bmp"] = "image/bmp", ["svg"] = "image/svg+xml", ["ico"] = "image/x-icon",
        ["pdf"] = "application/pdf", ["txt"] = "text/plain", ["md"] = "text/markdown", ["csv"] = "text/csv",
        ["json"] = "application/json", ["zip"] = "application/zip", ["mp3"] = "audio/mpeg", ["wav"] = "audio/wav",
        ["mp4"] = "video/mp4", ["webm"] = "video/webm", ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ["xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    };

    private readonly Vault _vault;

    internal AssetStore(Vault vault) => _vault = vault;

    internal object SyncRoot => _vault.SyncRoot;

    public Asset Import(string filePath, string? mime = null)
    {
        using var fs = File.OpenRead(filePath);
        return Import(fs, Path.GetFileName(filePath), mime);
    }

    public Asset Import(Stream content, string originalName, string? mime = null)
    {
        var ext = SafeExt(originalName);
        Directory.CreateDirectory(_vault.AssetsDir);
        var tmp = Path.Combine(_vault.AssetsDir, $".import-{Guid.NewGuid():N}.tmp");
        string hash;
        long size;
        try
        {
            using (var sha = SHA256.Create())
            using (var outFile = File.Create(tmp))
            using (var crypto = new CryptoStream(outFile, sha, CryptoStreamMode.Write))
            {
                content.CopyTo(crypto);
                crypto.FlushFinalBlock();
                hash = Convert.ToHexStringLower(sha.Hash!);
                size = outFile.Length;
            }

            lock (_vault.SyncRoot)
            {
                var existing = Get(hash);
                if (existing is not null)
                {
                    var existingPath = RawPath(existing);
                    if (IsValidOnDisk(existingPath, existing.Hash, size))
                    {
                        _vault.StorageProvider.OnAssetWritten(existing, existingPath);
                        return existing;
                    }
                }

                var asset = existing ?? new Asset(hash, ext, mime ?? MimeByExt.GetValueOrDefault(ext, "application/octet-stream"),
                    size, Path.GetFileName(originalName), _vault.Clock.NowMs);
                var target = RawPath(asset);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (!IsValidOnDisk(target, asset.Hash, size))
                {
                    try { File.Move(tmp, target, overwrite: true); }
                    catch (IOException) when (IsValidOnDisk(target, asset.Hash, size)) { /* concurrent identical content-addressed write */ }
                }
                if (existing is null)
                {
                    _vault.Connection.Exec(
                        "INSERT OR IGNORE INTO assets(hash, ext, mime, size, original_name, created_at) VALUES (@h,@e,@m,@s,@n,@t)",
                        ("@h", asset.Hash), ("@e", asset.Ext), ("@m", asset.Mime), ("@s", asset.Size), ("@n", asset.OriginalName), ("@t", asset.CreatedAt));
                }
                _vault.StorageProvider.OnAssetWritten(asset, target);
                return asset;
            }
        }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    private static bool IsValidOnDisk(string path, string expectedHash, long expectedSize)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var info = new FileInfo(path);
            if (info.Length != expectedSize) return false;
            using var fs = File.OpenRead(path);
            var actual = Convert.ToHexStringLower(SHA256.HashData(fs));
            return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public Asset? Get(string hash)
    {
        var rows = _vault.Connection.Query("SELECT hash, ext, mime, size, original_name, created_at FROM assets WHERE hash=@h",
            r => new Asset(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5)), ("@h", hash));
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>Resolves "asset:&lt;hash&gt;" to an asset.</summary>
    public Asset? Resolve(string? reference) =>
        reference is not null && reference.StartsWith(ReferencePrefix, StringComparison.Ordinal) ? Get(reference[ReferencePrefix.Length..]) : null;

    /// <summary>Local filesystem path for <paramref name="a"/>; fetches from remote storage on demand if missing locally.</summary>
    public string GetPath(Asset a)
    {
        var p = RawPath(a);
        if (!File.Exists(p)) _vault.StorageProvider.EnsureAssetAvailable(a, p);
        return p;
    }

    private string RawPath(Asset a) =>
        Path.Combine(_vault.AssetsDir, a.Hash[..2], a.Ext.Length > 0 ? $"{a.Hash}.{a.Ext}" : a.Hash);

    public IReadOnlyList<Asset> List() => _vault.Connection.Query(
        "SELECT hash, ext, mime, size, original_name, created_at FROM assets ORDER BY created_at",
        r => new Asset(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5)));

    /// <summary>Returns the chunk manifest for an indexed asset (or null if missing).</summary>
    public AssetChunkManifest? GetChunkManifest(string hash) =>
        AssetChunker.ReadManifest(AssetChunker.GetManifestPath(_vault.AssetsDir, hash));

    /// <summary>Reads and verifies one fixed-size chunk of an asset (for P2P block exchange / integrity checks).</summary>
    public byte[] ReadChunk(string hash, int chunkIndex, bool verifyHash = true)
    {
        var asset = Get(hash) ?? throw new KeyNotFoundException($"Asset {hash} not found.");
        var path = GetPath(asset);
        var manifest = GetChunkManifest(hash);
        if (manifest is null)
        {
            _vault.StorageProvider.OnAssetWritten(asset, path);
            manifest = GetChunkManifest(hash) ?? throw new InvalidOperationException($"Asset {hash} could not be chunk-indexed.");
        }
        return AssetChunker.ReadChunk(path, manifest, chunkIndex, verifyHash);
    }

    /// <summary>Ensures every existing asset file has an up-to-date chunk manifest.</summary>
    public int EnsureAllChunksIndexed()
    {
        var indexed = 0;
        foreach (var a in List())
        {
            var path = RawPath(a);
            if (!File.Exists(path)) continue;
            var manifestPath = AssetChunker.GetManifestPath(_vault.AssetsDir, a.Hash);
            if (AssetChunker.ReadManifest(manifestPath) is { TotalSize: var ts } && ts == a.Size) continue;
            _vault.StorageProvider.OnAssetWritten(a, path);
            indexed++;
        }
        return indexed;
    }

    /// <summary>
    /// Deletes assets that nothing references: blocks (including trashed ones), page icons/covers,
    /// database values/templates and page snapshots. Returns the number removed.
    /// </summary>
    public int CollectGarbage()
    {
        lock (_vault.SyncRoot)
        {
            var c = _vault.Connection;
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            void Scan(string text) => CollectReferences(text, referenced);

            foreach (var sql in new[]
            {
                "SELECT content || props FROM blocks WHERE instr(content || props, 'asset:') > 0 OR instr(props, 'hash') > 0",
                "SELECT COALESCE(icon, '') || ' ' || COALESCE(cover, '') FROM pages WHERE instr(COALESCE(icon, '') || COALESCE(cover, ''), 'asset:') > 0",
                "SELECT value FROM db_values WHERE instr(value, 'asset:') > 0",
                "SELECT payload FROM db_templates WHERE instr(payload, 'asset:') > 0 OR instr(payload, 'hash') > 0",
                "SELECT previous_json FROM revisions WHERE previous_json IS NOT NULL AND page_id IN (SELECT id FROM blocks) AND (instr(previous_json, 'asset:') > 0 OR instr(previous_json, 'hash') > 0)",
                "SELECT new_json FROM revisions WHERE new_json IS NOT NULL AND page_id IN (SELECT id FROM blocks) AND (instr(new_json, 'asset:') > 0 OR instr(new_json, 'hash') > 0)",
                "SELECT config FROM db_views WHERE instr(config, 'asset:') > 0",
            })
            {
                foreach (var text in c.Query(sql, r => r.GetString(0))) Scan(text);
            }
            foreach (var blob in c.Query("SELECT payload FROM snapshots", r => (byte[])r.GetValue(0)))
                Scan(SnapshotService.DecompressToJson(blob));

            var removed = 0;
            foreach (var a in List().Where(a => !referenced.Contains(a.Hash)))
            {
                var path = RawPath(a);
                if (File.Exists(path))
                {
                    try { File.Delete(path); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                }
                c.Exec("DELETE FROM assets WHERE hash=@h", ("@h", a.Hash));
                _vault.StorageProvider.OnAssetDeleted(a, path);
                removed++;
            }
            return removed;
        }
    }

    private static string SafeExt(string name)
    {
        var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return ext.Length is > 0 and <= 10 && ext.All(char.IsAsciiLetterOrDigit) ? ext : "bin";
    }

    internal static void CollectReferences(string text, HashSet<string> hashes)
    {
        // Snapshot payloads can contain JSON encoded inside a JSON string.
        if (text.Contains("hash", StringComparison.Ordinal))
            text = text.Replace("\\u0022", "\"").Replace("\\\"", "\"");
        foreach (Match match in ReferenceRegex().Matches(text))
            hashes.Add(match.Groups[1].Value.ToLowerInvariant());
    }

    [GeneratedRegex("""(?:asset:|"hash"\s*:\s*"(?=[0-9a-fA-F]{64}"))([0-9a-fA-F]{64})""")]
    private static partial Regex ReferenceRegex();
}
