using Skalda.Core.Revisions;
using Skalda.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Comments;

public enum ThreadStatus { Open, Resolved }

public sealed record CommentReaction(string Emoji, IReadOnlyList<string> AuthorNames, bool ByMe)
{
    public int Count => AuthorNames.Count;
}

/// <summary>One message in a thread. The author is fixed at creation: id (local id or SID), name and DOMAIN\user.</summary>
public sealed record BlockComment(
    string Id,
    string ThreadId,
    string? ParentId,
    string AuthorId,
    string AuthorName,
    string? AuthorDomainAccount,
    string Body,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? EditedUtc,
    bool IsDeleted,
    IReadOnlyList<CommentReaction> Reactions);

/// <summary>A conversation on a whole block (offsets null) or on a fragment of its text.</summary>
public sealed record BlockCommentThread(
    string Id,
    string PageId,
    string BlockId,
    int? StartOffset,
    int? EndOffset,
    string? QuotedText,
    ThreadStatus Status,
    bool IsDetached,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? ResolvedUtc,
    string? ResolvedBy,
    IReadOnlyList<BlockComment> Comments)
{
    public bool IsFragment => StartOffset is not null;
}

public sealed class CommentException(string message) : Exception(message);

/// <summary>Where a commented fragment lives after the block's text was edited.</summary>
public readonly record struct AnchorResult(int Start, int End, bool Detached);

public static class CommentAnchor
{
    /// <summary>
    /// Moves a fragment [<paramref name="start"/>, <paramref name="end"/>) of <paramref name="oldText"/> to its place in
    /// <paramref name="newText"/>. The edit is taken as one changed region (common prefix and suffix). Edits before the
    /// fragment shift it, edits after leave it, edits inside stretch or shrink it, and when the quoted words are gone the
    /// fragment is searched again by its text; if that fails it is reported as detached.
    /// </summary>
    public static AnchorResult Rebase(string oldText, string newText, int start, int end, string? quoted)
    {
        if (oldText == newText) return new AnchorResult(start, end, false);
        var maxPrefix = Math.Min(oldText.Length, newText.Length);
        var p = 0;
        while (p < maxPrefix && oldText[p] == newText[p]) p++;
        var s = 0;
        while (s < maxPrefix - p && oldText[^(s + 1)] == newText[^(s + 1)]) s++;
        var oldChangedEnd = oldText.Length - s;
        var delta = newText.Length - oldText.Length;

        if (end <= p) return new AnchorResult(start, end, false);                       // edit is after the fragment
        if (start >= oldChangedEnd) return new AnchorResult(start + delta, end + delta, false); // edit is before it
        if (start <= p && end >= oldChangedEnd)                                          // edit is inside it (or covers it exactly)
        {
            var ne = end + delta;
            return ne > start ? new AnchorResult(start, ne, false) : new AnchorResult(start, start, true);
        }
        // the edit crosses a border of the fragment: look for the quoted words again
        if (!string.IsNullOrEmpty(quoted))
        {
            var best = -1;
            var from = 0;
            while (from <= newText.Length - quoted.Length)
            {
                var i = newText.IndexOf(quoted, from, StringComparison.Ordinal);
                if (i < 0) break;
                if (best < 0 || Math.Abs(i - start) < Math.Abs(best - start)) best = i;
                from = i + 1;
            }
            if (best >= 0) return new AnchorResult(best, best + quoted.Length, false);
        }
        var cs = Math.Min(start, newText.Length);
        var ce = Math.Clamp(end + delta, cs, newText.Length);
        return new AnchorResult(cs, ce, true);
    }
}

/// <summary>Comment threads stored in the vault. They are not part of the undo history (a comment is a conversation, not an edit).</summary>
public sealed class CommentService
{
    private readonly Workspace _ws;
    private SqliteConnection C => _ws.Vault.Connection;

    internal CommentService(Workspace ws) => _ws = ws;

    /// <summary>Raised with the page id after any change to the comments of a page.</summary>
    public event EventHandler<string>? Changed;

    internal void NotifyExternalChange(string pageId) => Changed?.Invoke(this, pageId);

    // ------------------------------------------------------------------ reading

    public IReadOnlyList<BlockCommentThread> GetThreads(string pageId, bool includeResolved = true) =>
        Load("page_id=@k" + (includeResolved ? "" : " AND status='open'"), pageId);

    public IReadOnlyList<BlockCommentThread> GetThreadsForBlock(string blockId, bool includeResolved = true) =>
        Load("block_id=@k" + (includeResolved ? "" : " AND status='open'"), blockId);

    public BlockCommentThread? GetThread(string threadId) => Load("id=@k", threadId).FirstOrDefault();

    public int CountOpen(string pageId) =>
        Convert.ToInt32(C.Scalar("SELECT COUNT(*) FROM comment_threads WHERE page_id=@p AND status='open'", ("@p", pageId)));

    private List<BlockCommentThread> Load(string where, string key)
    {
        var heads = C.Query(
            $"SELECT id, page_id, block_id, start_offset, end_offset, quoted_text, status, detached, created_at, resolved_at, resolved_by FROM comment_threads WHERE {where} ORDER BY created_at, rowid",
            r => (Id: r.GetString(0), Page: r.GetString(1), Block: r.GetString(2), Start: r.Int64OrNull(3), End: r.Int64OrNull(4), Quote: r.StringOrNull(5),
                  Status: r.GetString(6), Detached: r.GetInt64(7) != 0, Created: r.GetInt64(8), Resolved: r.Int64OrNull(9), By: r.StringOrNull(10)),
            ("@k", key));
        var me = _ws.Author.Id;
        var result = new List<BlockCommentThread>(heads.Count);
        foreach (var h in heads)
        {
            var comments = C.Query(
                "SELECT id, thread_id, parent_id, author_id, author_name, author_domain, body, created_at, edited_at, deleted FROM comments WHERE thread_id=@t ORDER BY created_at, rowid",
                r => (Id: r.GetString(0), Parent: r.StringOrNull(2), AuthorId: r.GetString(3), Name: r.GetString(4), Domain: r.StringOrNull(5),
                      Body: r.GetString(6), Created: r.GetInt64(7), Edited: r.Int64OrNull(8), Deleted: r.GetInt64(9) != 0),
                ("@t", h.Id));
            var reactions = C.Query(
                "SELECT cr.comment_id, cr.emoji, cr.author_id, cr.author_name FROM comment_reactions cr JOIN comments c ON c.id=cr.comment_id WHERE c.thread_id=@t ORDER BY cr.rowid",
                r => (Comment: r.GetString(0), Emoji: r.GetString(1), Author: r.GetString(2), Name: r.GetString(3)), ("@t", h.Id));
            var list = comments.Select(c => new BlockComment(c.Id, h.Id, c.Parent, c.AuthorId, c.Name, c.Domain, c.Deleted ? "" : c.Body,
                DateTimeOffset.FromUnixTimeMilliseconds(c.Created), c.Edited is { } e ? DateTimeOffset.FromUnixTimeMilliseconds(e) : null, c.Deleted,
                reactions.Where(x => x.Comment == c.Id).GroupBy(x => x.Emoji)
                    .Select(g => new CommentReaction(g.Key, g.Select(x => x.Name).ToList(), g.Any(x => x.Author == me))).ToList())).ToList();
            result.Add(new BlockCommentThread(h.Id, h.Page, h.Block, (int?)h.Start, (int?)h.End, h.Quote,
                h.Status == "resolved" ? ThreadStatus.Resolved : ThreadStatus.Open, h.Detached,
                DateTimeOffset.FromUnixTimeMilliseconds(h.Created), h.Resolved is { } rs ? DateTimeOffset.FromUnixTimeMilliseconds(rs) : null, h.By, list));
        }
        return result;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>Starts a thread on a block, or on the fragment [start, end) of its text, with a first comment.</summary>
    public BlockCommentThread CreateThread(string blockId, string body, int? startOffset = null, int? endOffset = null)
    {
        body = RequireBody(body);
        var block = _ws.Blocks.Get(blockId) ?? throw new CommentException("The block does not exist.");
        var pageId = block.IsPageLike ? block.Id : block.PageId ?? throw new CommentException("The block is not on a page.");
        string? quoted = null;
        if (startOffset is not null || endOffset is not null)
        {
            var text = block.Content.PlainText;
            if (startOffset is null || endOffset is null || startOffset < 0 || endOffset > text.Length || startOffset >= endOffset)
                throw new CommentException("The selected fragment is outside the text of the block.");
            quoted = text[startOffset.Value..endOffset.Value];
        }
        var id = Ids.New();
        var now = _ws.Vault.Clock.NowMs;
        _ws.Vault.InTransaction(() =>
        {
            C.Exec("INSERT INTO comment_threads(id, page_id, block_id, start_offset, end_offset, quoted_text, status, created_at) VALUES (@id,@p,@b,@s,@e,@q,'open',@t)",
                ("@id", id), ("@p", pageId), ("@b", blockId), ("@s", startOffset), ("@e", endOffset), ("@q", quoted), ("@t", now));
            InsertComment(id, null, body, now);
            _ws.Revisions.RecordExternal(RevisionAction.Commented, pageId, blockId, null, CommentJson("thread", id, body));
        });
        Changed?.Invoke(this, pageId);
        return GetThread(id)!;
    }

    /// <summary>Adds a reply. <paramref name="parentCommentId"/> nests it under another comment of the thread.</summary>
    public BlockComment Reply(string threadId, string body, string? parentCommentId = null)
    {
        body = RequireBody(body);
        var t = GetThread(threadId) ?? throw new CommentException("The thread does not exist.");
        if (parentCommentId is not null && t.Comments.All(c => c.Id != parentCommentId)) throw new CommentException("The comment you reply to is not in this thread.");
        var now = _ws.Vault.Clock.NowMs;
        string id = "";
        _ws.Vault.InTransaction(() =>
        {
            id = InsertComment(threadId, parentCommentId, body, now);
            _ws.Revisions.RecordExternal(RevisionAction.Commented, t.PageId, t.BlockId, null, CommentJson("reply", id, body));
        });
        Changed?.Invoke(this, t.PageId);
        return GetThread(threadId)!.Comments.First(c => c.Id == id);
    }

    public void Edit(string commentId, string body)
    {
        body = RequireBody(body);
        var (thread, page, author, deleted) = Locate(commentId);
        if (author != _ws.Author.Id) throw new CommentException("You can only edit your own comments.");
        if (deleted) throw new CommentException("The comment was deleted.");
        C.Exec("UPDATE comments SET body=@b, edited_at=@t WHERE id=@id", ("@b", body), ("@t", _ws.Vault.Clock.NowMs), ("@id", commentId));
        Changed?.Invoke(this, page);
    }

    /// <summary>Deletes your own comment. A comment that has replies stays as a "deleted" stub; the last one removes the thread.</summary>
    public void Delete(string commentId)
    {
        var (threadId, page, author, _) = Locate(commentId);
        if (author != _ws.Author.Id) throw new CommentException("You can only delete your own comments.");
        var hasReplies = Convert.ToInt32(C.Scalar("SELECT COUNT(*) FROM comments WHERE parent_id=@id", ("@id", commentId))) > 0;
        _ws.Vault.InTransaction(() =>
        {
            if (hasReplies) C.Exec("UPDATE comments SET deleted=1, body='' WHERE id=@id", ("@id", commentId));
            else C.Exec("DELETE FROM comments WHERE id=@id", ("@id", commentId));
            var alive = Convert.ToInt32(C.Scalar("SELECT COUNT(*) FROM comments WHERE thread_id=@t AND deleted=0", ("@t", threadId)));
            if (alive == 0) C.Exec("DELETE FROM comment_threads WHERE id=@t", ("@t", threadId));
        });
        Changed?.Invoke(this, page);
    }

    public void SetResolved(string threadId, bool resolved)
    {
        var t = GetThread(threadId) ?? throw new CommentException("The thread does not exist.");
        if (resolved)
            C.Exec("UPDATE comment_threads SET status='resolved', resolved_at=@t, resolved_by=@by WHERE id=@id",
                ("@t", _ws.Vault.Clock.NowMs), ("@by", _ws.Author.Name), ("@id", threadId));
        else
            C.Exec("UPDATE comment_threads SET status='open', resolved_at=NULL, resolved_by=NULL WHERE id=@id", ("@id", threadId));
        Changed?.Invoke(this, t.PageId);
    }

    /// <summary>Adds your reaction, or removes it if you already reacted with this emoji. Returns true when it was added.</summary>
    public bool ToggleReaction(string commentId, string emoji)
    {
        if (string.IsNullOrWhiteSpace(emoji) || emoji.Length > 16) throw new CommentException("Pick an emoji.");
        var (_, page, _, deleted) = Locate(commentId);
        if (deleted) throw new CommentException("The comment was deleted.");
        var me = _ws.Author;
        var removed = C.Exec("DELETE FROM comment_reactions WHERE comment_id=@c AND author_id=@a AND emoji=@e", ("@c", commentId), ("@a", me.Id), ("@e", emoji)) > 0;
        if (!removed)
            C.Exec("INSERT INTO comment_reactions(comment_id, author_id, author_name, emoji) VALUES (@c,@a,@n,@e)", ("@c", commentId), ("@a", me.Id), ("@n", me.Name), ("@e", emoji));
        Changed?.Invoke(this, page);
        return !removed;
    }

    /// <summary>Called by the workspace after the text of a block changed: re-anchors the fragments commented in it.</summary>
    internal void OnBlockTextChanged(string blockId, string oldText, string newText)
    {
        if (oldText == newText) return;
        var rows = C.Query("SELECT id, page_id, start_offset, end_offset, quoted_text, detached FROM comment_threads WHERE block_id=@b AND start_offset IS NOT NULL",
            r => (Id: r.GetString(0), Page: r.GetString(1), S: (int)r.GetInt64(2), E: (int)r.GetInt64(3), Q: r.StringOrNull(4), D: r.GetInt64(5) != 0), ("@b", blockId));
        foreach (var t in rows)
        {
            var a = CommentAnchor.Rebase(oldText, newText, t.S, t.E, t.Q);
            var quote = a.Detached ? t.Q : newText[a.Start..a.End];
            C.Exec("UPDATE comment_threads SET start_offset=@s, end_offset=@e, quoted_text=@q, detached=@d WHERE id=@id",
                ("@s", a.Start), ("@e", a.End), ("@q", quote), ("@d", a.Detached ? 1 : 0), ("@id", t.Id));
        }
    }

    // ------------------------------------------------------------------ internals

    private string InsertComment(string threadId, string? parentId, string body, long now)
    {
        var a = _ws.Author;
        var id = Ids.New();
        C.Exec("INSERT INTO comments(id, thread_id, parent_id, author_id, author_name, author_domain, body, created_at) VALUES (@id,@t,@p,@ai,@an,@ad,@b,@now)",
            ("@id", id), ("@t", threadId), ("@p", parentId), ("@ai", a.Id), ("@an", a.Name), ("@ad", a.DomainAccount), ("@b", body), ("@now", now));
        return id;
    }

    private (string Thread, string Page, string Author, bool Deleted) Locate(string commentId)
    {
        var rows = C.Query("SELECT c.thread_id, t.page_id, c.author_id, c.deleted FROM comments c JOIN comment_threads t ON t.id=c.thread_id WHERE c.id=@id",
            r => (r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0), ("@id", commentId));
        return rows.Count == 0 ? throw new CommentException("The comment does not exist.") : rows[0];
    }

    private static string RequireBody(string body)
    {
        body = body?.Trim() ?? "";
        if (body.Length == 0) throw new CommentException("A comment cannot be empty.");
        if (body.Length > 20_000) throw new CommentException("A comment is limited to 20,000 characters.");
        return body;
    }

    private static string CommentJson(string kind, string id, string body) =>
        new System.Text.Json.Nodes.JsonObject { ["comment"] = new System.Text.Json.Nodes.JsonObject { ["kind"] = kind, ["id"] = id, ["text"] = body } }.ToJsonString();
}
