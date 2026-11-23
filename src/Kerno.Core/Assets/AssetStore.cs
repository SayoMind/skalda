using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Kerno.Core.History;
using Kerno.Core.Storage;

namespace Kerno.Core.Assets;

public sealed record Asset(string Hash, string Ext, string Mime, long Size, string OriginalName, long CreatedAt)
{
    /// <summary>The value stored in props/icon/cover fields to reference this asset.</summary>
    public string Reference => AssetStore.ReferencePrefix + Hash;
}

/// <summary>
/// Content-addressed file store: <c>assets/ab/abcdef…(sha256).ext</c>. Importing the same bytes twice stores
/// one file. Unreferenced files are removed by <see cref="CollectGarbage"/>.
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

            var existing = Get(hash);
            if (existing is not null && File.Exists(GetPath(existing))) return existing;

            var asset = existing ?? new Asset(hash, ext, mime ?? MimeByExt.GetValueOrDefault(ext, "application/octet-stream"),
                size, Path.GetFileName(originalName), _vault.Clock.NowMs);
            var target = GetPath(asset);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(tmp, target, overwrite: true);
            if (existing is null)
            {
                _vault.Connection.Exec(
                    "INSERT INTO assets(hash, ext, mime, size, original_name, created_at) VALUES (@h,@e,@m,@s,@n,@t)",
                    ("@h", asset.Hash), ("@e", asset.Ext), ("@m", asset.Mime), ("@s", asset.Size), ("@n", asset.OriginalName), ("@t", asset.CreatedAt));
            }
            return asset;
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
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

    public string GetPath(Asset a) => Path.Combine(_vault.AssetsDir, a.Hash[..2], a.Ext.Length > 0 ? $"{a.Hash}.{a.Ext}" : a.Hash);

    public IReadOnlyList<Asset> List() => _vault.Connection.Query(
        "SELECT hash, ext, mime, size, original_name, created_at FROM assets ORDER BY created_at",
        r => new Asset(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5)));

    /// <summary>
    /// Deletes assets that nothing references: blocks (including trashed ones), page icons/covers,
    /// database values/templates and page snapshots. Returns the number removed.
    /// </summary>
    public int CollectGarbage()
    {
        var c = _vault.Connection;
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        void Scan(string? text)
        {
            if (string.IsNullOrEmpty(text) || !text.Contains(ReferencePrefix, StringComparison.Ordinal)) return;
            foreach (Match m in ReferenceRegex().Matches(text)) referenced.Add(m.Groups[1].Value);
        }

        foreach (var sql in new[]
        {
            "SELECT content || props FROM blocks WHERE instr(content || props, 'asset:') > 0",
            "SELECT COALESCE(icon, '') || ' ' || COALESCE(cover, '') FROM pages WHERE instr(COALESCE(icon, '') || COALESCE(cover, ''), 'asset:') > 0",
            "SELECT value FROM db_values WHERE instr(value, 'asset:') > 0",
            "SELECT payload FROM db_templates WHERE instr(payload, 'asset:') > 0",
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
            c.Exec("DELETE FROM assets WHERE hash=@h", ("@h", a.Hash));
            var path = GetPath(a);
            if (File.Exists(path)) File.Delete(path);
            removed++;
        }
        return removed;
    }

    private static string SafeExt(string name)
    {
        var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return ext.Length is > 0 and <= 10 && ext.All(char.IsAsciiLetterOrDigit) ? ext : "bin";
    }

    [GeneratedRegex("asset:([0-9a-f]{64})")]
    private static partial Regex ReferenceRegex();
}
