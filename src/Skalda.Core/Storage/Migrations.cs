using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

/// <summary>
/// Ordered schema migrations. <c>PRAGMA user_version</c> holds the applied version. Never edit a
/// migration that has shipped; append a new one instead.
/// </summary>
public static class Migrations
{
    public static int LatestVersion => All.Count;

    internal static readonly IReadOnlyList<string> All =
    [
        // ---- v1: initial schema (see ARCHITECTURE.md) ----
        """
        CREATE TABLE blocks (
          id           TEXT PRIMARY KEY,
          type         TEXT NOT NULL,
          parent_id    TEXT REFERENCES blocks(id),
          page_id      TEXT,
          sort_key     TEXT NOT NULL,
          content      TEXT NOT NULL DEFAULT '[]',
          props        TEXT NOT NULL DEFAULT '{}',
          created_at   INTEGER NOT NULL,
          updated_at   INTEGER NOT NULL,
          deleted_at   INTEGER,
          deleted_root INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_blocks_parent ON blocks(parent_id, sort_key) WHERE deleted_at IS NULL;
        CREATE INDEX ix_blocks_page   ON blocks(page_id);
        CREATE INDEX ix_blocks_trash  ON blocks(deleted_at) WHERE deleted_root = 1;
        CREATE INDEX ix_blocks_children_all ON blocks(parent_id);

        CREATE TABLE pages (
          id            TEXT PRIMARY KEY REFERENCES blocks(id) ON DELETE CASCADE,
          title         TEXT NOT NULL DEFAULT '',
          icon          TEXT,
          cover         TEXT,
          cover_offset  REAL NOT NULL DEFAULT 0.5,
          font          TEXT NOT NULL DEFAULT 'sans',
          small_text    INTEGER NOT NULL DEFAULT 0,
          full_width    INTEGER NOT NULL DEFAULT 0,
          locked        INTEGER NOT NULL DEFAULT 0,
          favorite_key  TEXT
        );
        CREATE INDEX ix_pages_favorites ON pages(favorite_key) WHERE favorite_key IS NOT NULL;

        CREATE TABLE db_properties (
          id          TEXT PRIMARY KEY,
          database_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
          name        TEXT NOT NULL,
          type        TEXT NOT NULL,
          config      TEXT NOT NULL DEFAULT '{}',
          sort_key    TEXT NOT NULL
        );
        CREATE INDEX ix_db_properties_db ON db_properties(database_id, sort_key);

        CREATE TABLE db_values (
          page_id     TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
          property_id TEXT NOT NULL REFERENCES db_properties(id) ON DELETE CASCADE,
          value       TEXT NOT NULL,
          PRIMARY KEY (page_id, property_id)
        );
        CREATE INDEX ix_db_values_property ON db_values(property_id);

        CREATE TABLE db_views (
          id          TEXT PRIMARY KEY,
          database_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
          owner_block TEXT REFERENCES blocks(id) ON DELETE CASCADE,
          name        TEXT NOT NULL,
          type        TEXT NOT NULL,
          config      TEXT NOT NULL DEFAULT '{}',
          sort_key    TEXT NOT NULL
        );
        CREATE INDEX ix_db_views_db ON db_views(database_id, sort_key);

        CREATE TABLE db_templates (
          id          TEXT PRIMARY KEY,
          database_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
          name        TEXT NOT NULL,
          payload     TEXT NOT NULL,
          is_default  INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE links (
          source_block TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
          source_page  TEXT NOT NULL,
          target_page  TEXT NOT NULL,
          PRIMARY KEY (source_block, target_page)
        );
        CREATE INDEX ix_links_target ON links(target_page);

        CREATE TABLE assets (
          hash          TEXT PRIMARY KEY,
          ext           TEXT NOT NULL,
          mime          TEXT NOT NULL,
          size          INTEGER NOT NULL,
          original_name TEXT NOT NULL,
          created_at    INTEGER NOT NULL
        );

        CREATE TABLE snapshots (
          id         TEXT PRIMARY KEY,
          page_id    TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
          created_at INTEGER NOT NULL,
          reason     TEXT NOT NULL,
          payload    BLOB NOT NULL
        );
        CREATE INDEX ix_snapshots_page ON snapshots(page_id, created_at DESC);

        CREATE VIRTUAL TABLE search USING fts5(
          page_id UNINDEXED, block_id UNINDEXED, title, body, deleted UNINDEXED,
          tokenize = 'unicode61 remove_diacritics 2'
        );
        """,

        // ---- v2: comments and the revision (audit) log ----
        """
        CREATE TABLE comment_threads (
          id           TEXT PRIMARY KEY,
          page_id      TEXT NOT NULL,
          block_id     TEXT NOT NULL,
          start_offset INTEGER,
          end_offset   INTEGER,
          quoted_text  TEXT,
          status       TEXT NOT NULL DEFAULT 'open',
          detached     INTEGER NOT NULL DEFAULT 0,
          created_at   INTEGER NOT NULL,
          resolved_at  INTEGER,
          resolved_by  TEXT
        );
        CREATE INDEX ix_threads_page  ON comment_threads(page_id, created_at);
        CREATE INDEX ix_threads_block ON comment_threads(block_id);

        CREATE TABLE comments (
          id            TEXT PRIMARY KEY,
          thread_id     TEXT NOT NULL REFERENCES comment_threads(id) ON DELETE CASCADE,
          parent_id     TEXT,
          author_id     TEXT NOT NULL,
          author_name   TEXT NOT NULL,
          author_domain TEXT,
          body          TEXT NOT NULL,
          created_at    INTEGER NOT NULL,
          edited_at     INTEGER,
          deleted       INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_comments_thread ON comments(thread_id, created_at);

        CREATE TABLE comment_reactions (
          comment_id  TEXT NOT NULL REFERENCES comments(id) ON DELETE CASCADE,
          author_id   TEXT NOT NULL,
          author_name TEXT NOT NULL,
          emoji       TEXT NOT NULL,
          PRIMARY KEY (comment_id, author_id, emoji)
        );

        CREATE TABLE revisions (
          id            TEXT PRIMARY KEY,
          page_id       TEXT,
          block_id      TEXT,
          action        TEXT NOT NULL,
          author_id     TEXT NOT NULL,
          author_name   TEXT NOT NULL,
          author_domain TEXT,
          author_key    TEXT,
          timestamp     INTEGER NOT NULL,
          group_start   INTEGER NOT NULL,
          previous_json TEXT,
          new_json      TEXT,
          signature     TEXT
        );
        CREATE INDEX ix_revisions_page  ON revisions(page_id, timestamp);
        CREATE INDEX ix_revisions_block ON revisions(block_id, timestamp);
        """,

        // ---- v3: a background colour per page (a preset key or #RRGGBB; NULL = the theme's page colour) ----
        """
        ALTER TABLE pages ADD COLUMN background TEXT;
        """,

        // ---- v4: room above headings per page ('compact' | 'standard' | 'spacious'; NULL = standard) ----
        """
        ALTER TABLE pages ADD COLUMN heading_spacing TEXT;
        """,
    ];

    /// <summary>Applies pending migrations, each in its own transaction. Returns the resulting version.</summary>
    internal static int Apply(SqliteConnection c)
    {
        var current = Convert.ToInt32(c.Scalar("PRAGMA user_version"));
        if (current > LatestVersion)
            throw new VaultFormatException(
                $"This vault uses schema version {current}, but this version of Skalda supports up to {LatestVersion}. Update Skalda to open it.");

        for (var v = current + 1; v <= LatestVersion; v++)
        {
            c.Exec("BEGIN IMMEDIATE");
            try
            {
                c.Exec(All[v - 1]);
                c.Exec($"PRAGMA user_version = {v}");
                c.Exec("COMMIT");
            }
            catch
            {
                c.Exec("ROLLBACK");
                throw;
            }
        }
        return LatestVersion;
    }
}

public sealed class VaultFormatException(string message, Exception? inner = null) : Exception(message, inner);
