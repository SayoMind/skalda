using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Skalda.Core.Assets;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.Storage;

namespace Skalda.Core.P2P;

public sealed record LocalForkResult(string NewRootPageId, int PageCount, int AssetCount);

/// <summary>
/// Builds and materializes lossless section/page forks over P2P:
/// collects subtree blocks, page metadata, databases, and SHA-256 assets on the host;
/// downloads missing chunks, remaps IDs and internal <c>skalda://page/&lt;id&gt;</c> links,
/// and commits an autonomous offline copy into the guest's local <c>skalda.db</c>.
/// </summary>
public static partial class P2PForkService
{
    [GeneratedRegex(@"asset:([0-9a-fA-F]{64})")]
    private static partial Regex AssetPrefixRegex();

    [GeneratedRegex(@"""hash""\s*:\s*""([0-9a-fA-F]{64})""")]
    private static partial Regex AssetHashPropRegex();

    public static IReadOnlyList<RemotePageNode> BuildSectionTree(Workspace ws, string sectionPageId, bool includeSubpages = true)
    {
        var nodes = new List<RemotePageNode>();
        void Walk(string pageId, string? parentPageId)
        {
            var block = ws.Blocks.Get(pageId);
            if (block is null || block.IsDeleted || !block.IsPageLike) return;
            var meta = ws.Blocks.GetPageMeta(pageId);
            nodes.Add(new RemotePageNode(
                pageId,
                parentPageId,
                meta?.Title ?? "",
                meta?.Icon,
                meta?.Cover,
                block.SortKey,
                block.Type == BlockTypes.Database));

            if (!includeSubpages && pageId == sectionPageId) return;

            foreach (var child in ws.Blocks.GetChildren(pageId))
            {
                if (!child.IsDeleted && child.IsPageLike)
                    Walk(child.Id, pageId);
            }
        }
        Walk(sectionPageId, null);
        return nodes;
    }

    public static IReadOnlySet<string> CollectSectionAssetHashes(Workspace ws, string sectionPageId, bool includeSubpages)
    {
        var resp = BuildForkResponse(ws, sectionPageId, includeSubpages);
        return resp.Found
            ? new HashSet<string>(resp.AssetHashes, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public static SectionForkResponsePayload BuildForkResponse(Workspace ws, string rootPageId, bool includeSubpages)
    {
        var rootBlock = ws.Blocks.Get(rootPageId);
        if (rootBlock is null || rootBlock.IsDeleted || !rootBlock.IsPageLike)
            return new SectionForkResponsePayload(rootPageId, false, [], [], [], [], [], [], "Page not found.");

        var collectedBlocks = new List<Block>();
        var pageIds = new HashSet<string>(StringComparer.Ordinal);
        var dbIds = new HashSet<string>(StringComparer.Ordinal);

        void CollectBlockTree(Block b)
        {
            if (b.IsDeleted) return;
            collectedBlocks.Add(b);
            if (b.Type == BlockTypes.Page) pageIds.Add(b.Id);
            if (b.Type == BlockTypes.Database) { pageIds.Add(b.Id); dbIds.Add(b.Id); }

            foreach (var child in ws.Blocks.GetChildren(b.Id))
            {
                if (child.IsDeleted) continue;
                // When includeSubpages=false, still include direct rows of a database block,
                // while skipping arbitrary nested subpages of regular pages.
                var isDirectDbRow = b.Type == BlockTypes.Database && child.Type == BlockTypes.Page;
                if (!includeSubpages && child.IsPageLike && child.Id != rootPageId && !isDirectDbRow) continue;
                CollectBlockTree(child);
            }
        }

        CollectBlockTree(rootBlock);

        var pages = new List<SectionForkPageDto>();
        var assetHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void CollectHashes(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (Match m in AssetPrefixRegex().Matches(text)) assetHashes.Add(m.Groups[1].Value.ToLowerInvariant());
            foreach (Match m in AssetHashPropRegex().Matches(text)) assetHashes.Add(m.Groups[1].Value.ToLowerInvariant());
        }

        foreach (var pid in pageIds)
        {
            var meta = ws.Blocks.GetPageMeta(pid);
            if (meta is null) continue;
            pages.Add(new SectionForkPageDto(
                pid,
                meta.Title,
                meta.Icon,
                meta.Cover,
                meta.CoverOffset,
                meta.Font,
                meta.SmallText,
                meta.FullWidth,
                meta.Background,
                meta.HeadingSpacing));
            CollectHashes(meta.Icon);
            CollectHashes(meta.Cover);
        }

        var blocks = new List<SectionForkBlockDto>(collectedBlocks.Count);
        foreach (var b in collectedBlocks)
        {
            var contentJson = b.Content.ToJson();
            blocks.Add(new SectionForkBlockDto(
                b.Id,
                b.Type,
                b.ParentId,
                b.PageId,
                b.SortKey,
                contentJson,
                b.PropsJson,
                b.CreatedAt,
                b.UpdatedAt));
            CollectHashes(contentJson);
            CollectHashes(b.PropsJson);
        }

        var dbProps = new List<SectionForkDbPropDto>();
        var dbViews = new List<SectionForkDbViewDto>();
        var dbVals = new List<SectionForkDbValDto>();

        if (dbIds.Count > 0)
        {
            var conn = ws.Vault.Connection;
            foreach (var dbId in dbIds)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT id, database_id, name, type, config, sort_key FROM db_properties WHERE database_id=@id";
                    cmd.Parameters.AddWithValue("@id", dbId);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                        dbProps.Add(new SectionForkDbPropDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)));
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT id, database_id, owner_block, name, type, config, sort_key FROM db_views WHERE database_id=@id";
                    cmd.Parameters.AddWithValue("@id", dbId);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                        dbViews.Add(new SectionForkDbViewDto(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6)));
                }
            }

            foreach (var pid in pageIds)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT page_id, property_id, value FROM db_values WHERE page_id=@id";
                cmd.Parameters.AddWithValue("@id", pid);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var valJson = r.GetString(2);
                    dbVals.Add(new SectionForkDbValDto(r.GetString(0), r.GetString(1), valJson));
                    CollectHashes(valJson);
                }
            }
        }

        return new SectionForkResponsePayload(rootPageId, true, pages, blocks, dbProps, dbViews, dbVals, [.. assetHashes]);
    }

    private static bool VerifyLocalAssetSha256(Workspace ws, string expectedHash)
    {
        var asset = ws.Assets.Get(expectedHash);
        if (asset is null) return false;
        var path = ws.Assets.GetPath(asset);
        if (!File.Exists(path)) return false;
        using var fs = File.OpenRead(path);
        var actual = Convert.ToHexStringLower(SHA256.HashData(fs));
        return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<LocalForkResult> SaveLocalForkAsync(
        Workspace destWs,
        P2PCoordinator coordinator,
        string sectionPageId,
        string rootPageId,
        bool includeSubpages,
        string? targetParentPageId = null,
        CancellationToken ct = default,
        Func<Action, Task>? runOnWorkspaceAsync = null)
    {
        async Task<T> OnWsAsync<T>(Func<T> fn)
        {
            if (runOnWorkspaceAsync is null) return fn();
            T res = default!;
            await runOnWorkspaceAsync(() => res = fn()).ConfigureAwait(false);
            return res;
        }

        var resp = await coordinator.RequestSectionForkAsync(sectionPageId, rootPageId, includeSubpages, ct).ConfigureAwait(false);
        if (resp is null || !resp.Found)
            throw new InvalidOperationException(resp?.Error ?? "Failed to fetch remote page snapshot.");

        var downloadedAssets = 0;
        foreach (var rawHash in resp.AssetHashes)
        {
            var hash = rawHash.ToLowerInvariant();
            if (await OnWsAsync(() => VerifyLocalAssetSha256(destWs, hash)).ConfigureAwait(false))
                continue;

            var ok = await coordinator.DownloadAssetFromSectionAsync(sectionPageId, hash, ct).ConfigureAwait(false);
            if (!ok || !await OnWsAsync(() => VerifyLocalAssetSha256(destWs, hash)).ConfigureAwait(false))
                throw new InvalidDataException($"Asset {hash} failed transfer or SHA-256 integrity verification.");
            downloadedAssets++;
        }

        return await OnWsAsync(() => CommitForkToWorkspace(destWs, resp, targetParentPageId, downloadedAssets)).ConfigureAwait(false);
    }

    private static LocalForkResult CommitForkToWorkspace(
        Workspace destWs,
        SectionForkResponsePayload resp,
        string? targetParentPageId,
        int downloadedAssets)
    {
        var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var byId = resp.Blocks.ToDictionary(b => b.Id, StringComparer.Ordinal);
        if (!byId.TryGetValue(resp.RootPageId, out var root)) throw new InvalidDataException("Missing fork root.");
        var children = resp.Blocks.Where(b => b.Id != root.Id).ToLookup(b => b.ParentId);
        var ordered = new List<SectionForkBlockDto> { root };
        for (var index = 0; index < ordered.Count; index++)
            ordered.AddRange(children[ordered[index].Id]);
        if (ordered.Count != byId.Count) throw new InvalidDataException("Disconnected or cyclic fork.");
        foreach (var b in ordered) idMap[b.Id] = Ids.New();
        foreach (var p in resp.DbProperties) idMap[p.Id] = Ids.New();
        foreach (var v in resp.DbViews) idMap[v.Id] = Ids.New();

        string RemapId(string oldId) => idMap.TryGetValue(oldId, out var next) ? next : oldId;

        string RemapLinks(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;
            var result = json;
            foreach (var (oldId, newId) in idMap)
            {
                if (result.Contains(oldId, StringComparison.Ordinal))
                    result = result.Replace(oldId, newId, StringComparison.Ordinal);
            }
            return result;
        }

        var newRootId = RemapId(resp.RootPageId);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        destWs.Vault.InTransaction(() =>
        {
            var conn = destWs.Vault.Connection;
            var rootSortKey = FractionalIndex.Between(destWs.Blocks.GetChildren(targetParentPageId).LastOrDefault()?.SortKey, null);

            foreach (var b in ordered)
            {
                var newId = RemapId(b.Id);
                var isRoot = b.Id == resp.RootPageId;
                var newParent = isRoot ? targetParentPageId : (b.ParentId is null ? null : RemapId(b.ParentId));
                var newPage = isRoot ? targetParentPageId : (b.PageId is null ? null : RemapId(b.PageId));
                var sortKey = isRoot ? rootSortKey : CrdtWorkspaceBridge.SafeSortKey(b.SortKey);
                var content = CrdtWorkspaceBridge.SanitizeContentJson(RemapLinks(b.ContentJson), $"Fork block={b.Id}");
                var props = CrdtWorkspaceBridge.SanitizePropsJson(RemapLinks(b.PropsJson), $"Fork block={b.Id}");

                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root)
                    VALUES(@id, @t, @par, @pg, @sk, @c, @pr, @ca, @ua, NULL, 0)
                    """;
                cmd.Parameters.AddWithValue("@id", newId);
                cmd.Parameters.AddWithValue("@t", b.Type);
                cmd.Parameters.AddWithValue("@par", (object?)newParent ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@pg", (object?)newPage ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@sk", sortKey);
                cmd.Parameters.AddWithValue("@c", content);
                cmd.Parameters.AddWithValue("@pr", props);
                cmd.Parameters.AddWithValue("@ca", b.CreatedAt);
                cmd.Parameters.AddWithValue("@ua", now);
                cmd.ExecuteNonQuery();
            }

            foreach (var p in resp.Pages)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO pages(id, title, icon, cover, cover_offset, font, small_text, full_width, locked, background, heading_spacing)
                    VALUES(@id, @ti, @ic, @co, @off, @fn, @st, @fw, 0, @bg, @hs)
                    """;
                cmd.Parameters.AddWithValue("@id", RemapId(p.Id));
                cmd.Parameters.AddWithValue("@ti", p.Title);
                cmd.Parameters.AddWithValue("@ic", (object?)p.Icon ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@co", (object?)p.Cover ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@off", p.CoverOffset);
                cmd.Parameters.AddWithValue("@fn", p.Font);
                cmd.Parameters.AddWithValue("@st", p.SmallText ? 1 : 0);
                cmd.Parameters.AddWithValue("@fw", p.FullWidth ? 1 : 0);
                cmd.Parameters.AddWithValue("@bg", (object?)p.Background ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@hs", p.HeadingSpacing);
                cmd.ExecuteNonQuery();
            }

            foreach (var prop in resp.DbProperties)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO db_properties(id, database_id, name, type, config, sort_key)
                    VALUES(@id, @db, @nm, @tp, @cf, @sk)
                    """;
                cmd.Parameters.AddWithValue("@id", RemapId(prop.Id));
                cmd.Parameters.AddWithValue("@db", RemapId(prop.DatabaseId));
                cmd.Parameters.AddWithValue("@nm", prop.Name);
                cmd.Parameters.AddWithValue("@tp", prop.Type);
                cmd.Parameters.AddWithValue("@cf", CrdtWorkspaceBridge.SanitizePropsJson(RemapLinks(prop.ConfigJson), "property"));
                cmd.Parameters.AddWithValue("@sk", CrdtWorkspaceBridge.SafeSortKey(prop.SortKey));
                cmd.ExecuteNonQuery();
            }

            foreach (var view in resp.DbViews)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO db_views(id, database_id, owner_block, name, type, config, sort_key)
                    VALUES(@id, @db, @ob, @nm, @tp, @cf, @sk)
                    """;
                cmd.Parameters.AddWithValue("@id", RemapId(view.Id));
                cmd.Parameters.AddWithValue("@db", RemapId(view.DatabaseId));
                // Only preserve owner_block when it was part of the forked block tree (prevents FK failures)
                cmd.Parameters.AddWithValue("@ob", view.OwnerBlock is not null && idMap.ContainsKey(view.OwnerBlock) ? RemapId(view.OwnerBlock) : DBNull.Value);
                cmd.Parameters.AddWithValue("@nm", view.Name);
                cmd.Parameters.AddWithValue("@tp", view.Type);
                cmd.Parameters.AddWithValue("@cf", CrdtWorkspaceBridge.SanitizePropsJson(RemapLinks(view.ConfigJson), "view"));
                cmd.Parameters.AddWithValue("@sk", CrdtWorkspaceBridge.SafeSortKey(view.SortKey));
                cmd.ExecuteNonQuery();
            }

            foreach (var val in resp.DbValues)
            {
                var mappedPage = RemapId(val.PageId);
                var mappedProp = RemapId(val.PropertyId);
                if (!idMap.ContainsKey(val.PageId) || !idMap.ContainsKey(val.PropertyId)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO db_values(page_id, property_id, value) VALUES(@pg, @pr, @v)";
                cmd.Parameters.AddWithValue("@pg", mappedPage);
                cmd.Parameters.AddWithValue("@pr", mappedProp);
                cmd.Parameters.AddWithValue("@v", CrdtWorkspaceBridge.SafeValue(RemapLinks(val.ValueJson)));
                cmd.ExecuteNonQuery();
            }
        });

        var remappedPages = resp.Pages.Select(p => RemapId(p.Id)).ToHashSet(StringComparer.Ordinal);
        var remappedBlocks = resp.Blocks.Select(b => RemapId(b.Id)).ToHashSet(StringComparer.Ordinal);
        remappedBlocks.UnionWith(remappedPages);
        destWs.NotifyExternalChange(remappedBlocks, remappedPages);
        return new LocalForkResult(newRootId, resp.Pages.Count, downloadedAssets);
    }
}
