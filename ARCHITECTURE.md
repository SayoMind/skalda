# Skalda — Architecture

Skalda is a local-first, 100% offline block-based workspace for Windows with a native WinUI 3 UI.
The domain lives in a portable .NET core so it can later be hosted on Linux/macOS/Android.

## Toolchain (pinned)

| Item | Version | Notes |
|---|---|---|
| .NET SDK | 10.0.404 (LTS) | The spec asked for .NET 8/9; both reach end of support in Nov 2026, so the current LTS is used. Core still has no Windows dependency. |
| Windows App SDK | 2.7.0 | Unpackaged and self-contained (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`) |
| Windows SDK BuildTools | 10.0.28000.2957 | No Visual Studio needed; `dotnet build` is enough |
| Microsoft.Data.Sqlite | 10.0.15 | Bundled `e_sqlite3` with FTS5, JSON1 and WAL (checked at runtime by `SqliteCapabilities`) |
| CommunityToolkit.Mvvm | 8.4.2 | ViewModels (source generators) |
| xUnit 2.9.3 / FlaUI.UIA3 5.0.0 | | Core tests / UI automation |

Package versions are central (`Directory.Packages.props`). Shared build settings are in `Directory.Build.props`.

## Solution layout

```
Skalda.sln
├─ src/
│  ├─ Skalda.Core/            net10.0 — NO Windows/WinUI references (enforced by ArchitectureTests)
│  │  ├─ Storage/            SQLite connection, migrations, repositories, FTS5 indexer
│  │  ├─ Model/              Block, Page, RichText (spans + marks), Database schema types
│  │  ├─ Editing/            Operations (insert/delete/update/move), Undo/Redo stack, block transforms, lossless ClipboardPasteParser (CF_HTML + PlainText)
│  │  ├─ Databases/          Property types, values, filters (AND/OR trees), sorts, grouping, rollups
│  │  ├─ Formulas/           Lexer → Pratt parser → AST → evaluator (Notion 2.0-compatible syntax)
│  │  ├─ Assets/             Content-addressed file store (SHA-256) under <vault>/assets
│  │  ├─ History/            Page snapshots, trash (soft delete / restore / purge)
│  │  ├─ Search/             FTS5 queries, ranking, snippets
│  │  ├─ NotionCompat/       Notion export ZIP import/export, Markdown/CSV/HTML/JSON, Notion API JSON
│  │  ├─ Theming/            OKLCH color space, WCAG, harmony, gradient engine, color wheel geometry, grain, theme JSON, presets
│  │  └─ Localization/       ILocalizationService, plural rules, Strings/<tag>.json (12 embedded dictionaries)
│  ├─ Skalda.ViewModels/      net10.0, CommunityToolkit.Mvvm — platform-neutral view models (no WinUI;
│  │                         enforced by its ArchitectureTests): MainViewModel, sidebar tree, tabs,
│  │                         search, trash, AppSettings/SettingsStore, LaunchOptions, VaultLauncher,
│  │                         IDialogService (implemented by the UI layer), Settings/ (settings hub),
│  │                         Layout/ (AdaptiveLayoutManager), BackupService
│  └─ Skalda.UI.WinUI/        net10.0-windows10.0.19041.0, WinUI 3 — a thin view layer that binds (x:Bind)
│     ├─ Views/              PageView, PageEditorView, BlockView, Database/ (DatabaseView, CellView)
│     ├─ Helpers/            x:Bind functions (Bind), Loc (localized XAML text), RichTextBridge, splitter
│     └─ Services/           Windows-only adapters (ContentDialog, folder picker), LayoutAuditRunner
│  └─ Skalda.Setup/           net10.0-windows WinForms web installer (single file, ~47 MB)
└─ tests/
   ├─ Skalda.Core.Tests/       xUnit: storage, formulas, DB engine, undo, trash, FTS, Notion round-trip
   ├─ Skalda.ViewModels.Tests/ xUnit: shell behaviour without a window (fake dialogs, temp vaults), settings, layout
   ├─ Skalda.Setup.Tests/      xUnit: installer engine against a fake package, temp folders and a temp registry key
   └─ Skalda.UI.Tests/         FlaUI drives the real Skalda.exe through UI Automation; layout audit at 720p–16K
scripts/release-milestone.ps1  build, test, package, installer, tag, push, GitHub release
```

### Dependency rule

`Skalda.UI.WinUI → Skalda.ViewModels → Skalda.Core → Microsoft.Data.Sqlite`. Core never references the UI,
and the view models never reference WinUI. Platform services
(clipboard, dialogs, OS theme) are defined as interfaces in Core where Core needs them, and are
implemented in the UI layer. `ArchitectureTests` fails the build if Core picks up a Windows/WinUI
assembly or a `-windows` TFM.

## Vault (workspace) on disk

A vault is a plain folder. To move or back up a workspace, copy the folder.

```
<Vault>/
├─ skalda.db          SQLite, journal_mode=WAL, foreign_keys=ON
├─ skalda.db-wal/-shm (transient)
├─ vault.json        { "formatVersion": 1, "name": "...", "id": "..." }
└─ assets/
   └─ ab/abcdef…(sha256).ext    content-addressed, deduplicated
```

Default vault: `%USERPROFILE%\Documents\Skalda\Default`. The user can create or open other vaults.
The app-level settings (recent vaults, theme) live in `%LOCALAPPDATA%\Skalda\settings.json`.
Crash logs go to `%LOCALAPPDATA%\Skalda\logs`.

## Data model

Everything visible is a **block**. A page is a block of type `page`. A database is a block of type
`database` (full-page or inline). A database row is a `page` whose parent is the database.
Ordering uses **fractional index keys** (`sort_key TEXT`), so a move or insert rewrites only one row.

### Schema (migration 1)

```sql
PRAGMA user_version = <schema version>;

CREATE TABLE blocks (
  id          TEXT PRIMARY KEY,            -- GUID (N format)
  type        TEXT NOT NULL,               -- paragraph, heading_1..3, bulleted, numbered, todo, toggle,
                                           -- toggle_heading_1..3, quote, callout, divider, toc, code,
                                           -- table, table_row, image, file, bookmark, equation,
                                           -- synced_source, synced_ref, page, database, linked_view,
                                           -- column_list, column
  parent_id   TEXT REFERENCES blocks(id),  -- NULL = workspace root page
  page_id     TEXT,                        -- nearest ancestor page (for fast page loads)
  sort_key    TEXT NOT NULL,               -- fractional index among siblings
  content     TEXT NOT NULL DEFAULT '[]',  -- JSON rich text: [{t:"text", marks:{b,i,u,s,code,color,bg,link}, mention?, date?, eq?}]
  props       TEXT NOT NULL DEFAULT '{}',  -- JSON type-specific (checked, language, color, emoji, width ratio…)
  created_at  INTEGER NOT NULL,            -- unix ms UTC
  updated_at  INTEGER NOT NULL,
  deleted_at  INTEGER,                     -- soft delete (trash); NULL = alive
  deleted_root INTEGER NOT NULL DEFAULT 0  -- 1 = the user deleted this block (restore point)
);
CREATE INDEX ix_blocks_parent ON blocks(parent_id, sort_key) WHERE deleted_at IS NULL;
CREATE INDEX ix_blocks_page   ON blocks(page_id);
CREATE INDEX ix_blocks_trash  ON blocks(deleted_at) WHERE deleted_root = 1;

CREATE TABLE pages (                       -- 1:1 with blocks of type page/database
  id            TEXT PRIMARY KEY REFERENCES blocks(id) ON DELETE CASCADE,
  title         TEXT NOT NULL DEFAULT '',
  icon          TEXT,                       -- emoji ("📓") or "asset:<sha256>"
  cover         TEXT,                       -- "gradient:<n>" | "color:#RRGGBB" | "asset:<sha256>"
  cover_offset  REAL NOT NULL DEFAULT 0.5,  -- vertical position 0..1 (Reposition)
  font          TEXT NOT NULL DEFAULT 'sans', -- sans | serif | mono
  small_text    INTEGER NOT NULL DEFAULT 0,
  full_width    INTEGER NOT NULL DEFAULT 0,
  locked        INTEGER NOT NULL DEFAULT 0,
  favorite_key  TEXT                        -- non-NULL = in Favorites, ordered by key
);

CREATE TABLE db_properties (
  id          TEXT PRIMARY KEY,
  database_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
  name        TEXT NOT NULL,
  type        TEXT NOT NULL,   -- title,text,number,select,multi_select,status,date,checkbox,url,email,
                               -- phone,files,relation,rollup,formula,created_time,last_edited_time
  config      TEXT NOT NULL DEFAULT '{}', -- options/colors, number format, relation target+synced prop,
                                          -- rollup {relation,property,fn}, formula expression, status groups
  sort_key    TEXT NOT NULL
);

CREATE TABLE db_values (                   -- one row per (row page, property); title is pages.title
  page_id     TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
  property_id TEXT NOT NULL REFERENCES db_properties(id) ON DELETE CASCADE,
  value       TEXT NOT NULL,               -- JSON typed value
  PRIMARY KEY (page_id, property_id)
);

CREATE TABLE db_views (
  id          TEXT PRIMARY KEY,
  database_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
  owner_block TEXT REFERENCES blocks(id) ON DELETE CASCADE, -- linked_view block that owns it (NULL = source db)
  name        TEXT NOT NULL,
  type        TEXT NOT NULL,   -- table, board, gallery, list, calendar, timeline
  config      TEXT NOT NULL DEFAULT '{}', -- filter tree, sorts, group_by, visible/ordered props, widths,
                                          -- calc per column, card cover/size, date props, hide empty groups
  sort_key    TEXT NOT NULL
);

CREATE TABLE db_templates (
  id TEXT PRIMARY KEY, database_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
  name TEXT NOT NULL, payload TEXT NOT NULL, is_default INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE links (                       -- page mentions / links (for Backlinks)
  source_block TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
  source_page  TEXT NOT NULL,
  target_page  TEXT NOT NULL,
  PRIMARY KEY (source_block, target_page)
);
CREATE INDEX ix_links_target ON links(target_page);

CREATE TABLE assets (
  hash TEXT PRIMARY KEY, ext TEXT NOT NULL, mime TEXT NOT NULL,
  size INTEGER NOT NULL, original_name TEXT NOT NULL, created_at INTEGER NOT NULL
);

CREATE TABLE snapshots (                   -- page version history
  id TEXT PRIMARY KEY, page_id TEXT NOT NULL REFERENCES blocks(id) ON DELETE CASCADE,
  created_at INTEGER NOT NULL, reason TEXT NOT NULL, payload BLOB NOT NULL -- gzip JSON subtree
);
CREATE INDEX ix_snapshots_page ON snapshots(page_id, created_at DESC);

CREATE VIRTUAL TABLE search USING fts5(
  page_id UNINDEXED, block_id UNINDEXED, title, body, deleted UNINDEXED,
  tokenize = 'unicode61 remove_diacritics 2'
);
```

Notes on the schema as implemented:
- `page_id` is the nearest page-like ancestor, **not counting the block itself**. So `page_id = P`
  returns exactly what page P shows: its content tree plus the link blocks of its child pages. Root
  pages have `NULL`.
- An FTS row uses its block's SQLite `rowid` as its own `rowid`, so updating a block's index row needs
  no scan. Page titles go in `title` (on the page block's row); block text goes in `body`.
- An extra index, `ix_blocks_children_all (parent_id)`, covers subtree walks that include trashed rows.

The indexer in Core (not SQL triggers) keeps the FTS index in sync, because the indexed text is
plain text taken from rich-text JSON. Deleted items stay indexed with `deleted=1`, so you can
search the trash.

## Key mechanisms

- **Autosave**: the UI debounces edits for about 400 ms into `Operation`s. Core applies each batch in
  one SQLite transaction. A snapshot is taken when a page is first edited in a session, then at most
  every 10 min, and before a restore.
- **Entry point**: `Workspace` opens or creates a vault. It exposes `Blocks`, `Search`, `Trash`,
  `Snapshots`, `Assets` and `CreateEditor()`, and raises `Workspace.Changed` after every committed
  transaction.
- **Undo/Redo**: each `Operation` (InsertBlock, DeleteBlock, UpdateBlock, MoveBlock, SetPageMeta,
  SetValue, …) can be inverted. One user gesture is one transaction of operations. The stack is
  kept per window.
- **Trash**: deleting sets `deleted_at` on the subtree and `deleted_root=1` on the root. Restore clears
  them. Purge deletes rows; FK cascades clean up dependent tables. Unreferenced assets are
  garbage-collected.
- **Synced blocks**: a `synced_source` holds the children. A `synced_ref` (props.source) renders the
  source's children, so an edit anywhere changes the single source.
- **Columns**: `column_list` → `column` (props.ratio) → child blocks.
- **Relations**: values store target page IDs. A two-way relation stores the paired property id
  and both sides are updated in one transaction. Rollups and formulas are computed (not stored),
  with cycle detection.
- **Database values**: stored cell JSON per type is documented on `Databases.Cells`. Title, created/
  last-edited time, rollups and formulas are never stored. For queries, cells become `Databases.Value`
  (null/text/number/bool/date/page/list/error); filters, sorts, grouping, aggregates and formulas all
  work on `Value`. Select values are option ids on disk and option names at runtime.
- **Queries**: `DatabaseService.Query(viewId)` runs filter → sort → group → calculate in memory over one
  database (plus related databases for relations and rollups), loading each one once per query.
- **Formula pipeline**: `Formulas.Lexer` → `Parser` (Pratt; `a.f(b)` ≡ `f(a,b)`) → AST → `Interpreter`
  (lazy control flow, `let`/`current`/`index` scopes) and `Builtins`, all over `Databases.Value`.
  `FormulaEngine` caches parsed formulas, turns every error into an `ErrorValue`, and offers `Check()`
  for the editor. It plugs into `DatabaseService.FormulaEngine` through `IFormulaEngine`; property
  access goes through `FormulaContext.Prop`, which is how the evaluator detects cycles.
- **Formulas**: Notion-2.0-style expression language: `prop("x")`, `if`, `ifs`, `and/or/not`,
  arithmetic, comparisons, `concat`, `length`, `contains`, `replace`, `format`, `toNumber`, `now`,
  `dateAdd`, `dateSubtract`, `dateBetween`, `formatDate`, `round/floor/ceil/abs/min/max`, lists
  (`map/filter` with `current`), `let`.

## UI layer (WinUI 3)

- **Startup**: `App` parses `--vault <folder>` and `--settings-dir <folder>` (`LaunchOptions`; the
  `SKALDA_SETTINGS_DIR` env var also works). It loads `settings.json` and opens the `--vault`, else the
  last vault, else the default vault. A new vault gets a "Getting started" page (not undoable). If a
  vault cannot be opened, the app falls back to the default vault and shows the reason in an InfoBar.
- **Window**: one `MainWindow` with a custom title bar. Only `TitleDragArea` is the drag region, so the
  buttons in the title bar stay clickable. Mica backdrop and a theme (system/light/dark) with matching
  caption-button colors. Switching vaults opens a new window on the new folder and closes the old one.
- **Sidebar**: favorites and a `TreeView` of pages/databases (database rows are not shown), plus a
  resizable splitter (180–480 px) and a collapsible sidebar (Ctrl+\). The tree is rebuilt from
  `BlockStore.GetPageTree()` after every change and reconciled in place, so expansion and scroll
  position survive. Drag and drop: top quarter = before, bottom quarter = after, middle = inside;
  a move goes through `SidebarViewModel.Move` → `MoveBlock`.
- **Tabs**: a `TabView` of `PageTabViewModel`s. Open tabs, the active tab, expanded nodes and recent
  pages are saved per vault id in `settings.json`.
- **Page**: `PageView` shows the cover, icon (emoji picker), title (edits in place and commits on
  Enter/blur as one undo step) and the page menu (font, small text, full width, lock, favorite, trash).
  The content below it is the block editor.
- **Overlays**: search (Ctrl+P/Ctrl+K, arrow keys + Enter, highlighted snippets, recent pages,
  "include trash") and the trash panel (filter, restore, delete forever, empty — destructive actions are
  confirmed).
- **Shortcuts**: Ctrl+N new page, Ctrl+W close tab, Ctrl+Tab / Ctrl+Shift+Tab switch tabs,
  Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z undo/redo (text boxes keep their own undo), Esc closes overlays.
- **Block editor**: `PageEditorView` hosts an `ItemsControl` of `BlockView`s. The template is set from
  code because a XAML self-reference does not compile. Each `BlockView` renders one block, its children
  and its gutter. All editing decisions are made in `Skalda.ViewModels.BlockEditor.PageEditorViewModel`,
  which uses Core's `BlockCommands` and `MarkdownShortcuts`; the view only forwards text changes and keys.
  Text blocks are `RichEditBox`es converted by `Helpers/RichTextBridge`.
- **Database UI**: `Skalda.ViewModels.Databases.DatabaseViewModel` owns everything about one database
  view surface (full page, inline block or linked view). Every edit goes through `DatabaseService` on the
  window's editor, so it is undoable, and the model refreshes from `Workspace.Changed` through its tab or
  page editor. `Views/Database/DatabaseView` is built in code from the view model and rebuilt when
  `Version` changes (columns, groups and cards are data-driven). `CellView` is shared by tables, cards and
  row pages. Note for UI tests: panels such as the table `Grid` have no UIA peer, so tests target headers,
  cells and buttons (their automation names are `"<Property>: <value>"`).
- **Notion compatibility** (`Skalda.Core/NotionCompat`): importers build `ImportBlock` trees
  (`NotionMarkdown`, `NotionHtml`, `NotionApi.FromBlocks`) and `NotionImporter` writes them. It plans
  every file first and assigns ids up front, so links between pages become mentions. Each import or
  restore runs inside `Editor.Group`: one undo step, rolled back if anything throws. Exporters share
  `ExportPlan` (Notion's "Title id" layout). `SkaldaJson` is the lossless format, built on
  `SubtreeCapture` + `InsertSubtree` with id remapping and a column whitelist.
- **Editor text and focus rules** (each one was a real bug):
  1. The view reports text to the model synchronously from `TextChanging` (`TextChanged` is coalesced),
     and syncs again before structural keys (Enter, Backspace, Tab…).
  2. Typing is buffered in the model and committed after 400 ms idle, on blur, or before any structural
     edit, so one pause is one undo step and undo never loses text.
  3. A model-driven reload never overwrites text the user typed but had not reported yet (`_lastSent`
     and `_lastCodeSent`). After a reload, the last-sent text is set to the model's text.
  4. Focus requests are applied synchronously after `UpdateLayout()` when the target view exists, never
     from inside `TextChanging`. Retries run at High priority so they are not overtaken by keystrokes.
  5. A block that stops being text keeps a hidden `RichEditBox`; keys that still reach it are forwarded
     (```` ``` ```` → code) and are otherwise ignored.
- **UI test hooks**: important elements set `AutomationProperties.AutomationId`. Collapsed elements
  and panels with no automation peer don't appear in UIA, and `TreeView` replaces its own
  AutomationId. `AppSession` always launches Skalda on a temp vault and temp settings folder.

## Localization, settings and adaptive layout

- **Strings.** All user-visible text is in `Skalda.Core/Localization/Strings/<tag>.json` (en-US is the master; a key is a plain
  string or an object of CLDR plural forms). `ILocalizationService` formats text, numbers, dates and file sizes for the
  active language; `LocalizationService.Resolve` maps any culture name to the closest of the 12 supported tags. XAML uses
  `h:Loc.Text="key"` (also `Content`, `Header`, `Placeholder`, `Tooltip`, `AutomationName`); code uses `L.T("key")`,
  `L.Plural("key", n)`. Never write a literal user-facing string: `LocalizationCoverageTests` fails the build.
  Adding a language: add a `LanguageInfo` and a JSON file; `DictionaryTests` then demands all keys and plural forms.
- **Switching** the language raises `ILocalizationService.LanguageChanged`: `Loc.Refresh()` re-translates XAML, the view models
  re-translate what they hold, views built in code rebuild on `MainViewModel.LocalizationRefreshed`. Tabs stay open.
  Arabic sets `RootGrid.FlowDirection = RightToLeft`.
- **Settings.** `AppSettings` (JSON) holds every preference; `SettingsViewModel` is the hub (overlay, 8 categories). A setter
  saves and applies at once. Preferences of features that do not exist yet (accounts, LAN collaboration, reminders, AI) are only stored.
- **Layout.** `AdaptiveLayoutManager.Compute(widthDip, heightDip, dpiScale, …)` is a pure function returning `LayoutMetrics`
  (mode, floating sidebar, compact toolbars, frozen column, stacked columns, text-column width, UiZoom). `MainWindow` feeds it
  the size of `ZoomHost` (or the simulated one) and applies the result; views bind to `MainViewModel.Metrics`.
  Rules: every clickable control ≥ 32×32 DIPs; text wraps or ends in an ellipsis inside a constrained `Grid` column, never a `StackPanel`;
  icons are vectors (`FontIcon`/`PathIcon`).
- **Audit.** `Skalda.exe --viewport 7680x4320@250 --audit-out report.json` lays the app out at that size, walks every screen and
  reports defects; `ResolutionAuditTests` runs it over the resolution/DPI/language matrix.

## Appearance: materials and gradient themes

- **Core (`Skalda.Core/Theming`, no UI):** `ColorSpace` (sRGB ⇄ OKLab ⇄ OKLCH, gamut mapping that keeps lightness and hue, OKLab mixing),
  `Wcag` (contrast, `EnsureContrast`), `ThemeSpec` (1–3 HEX colors, harmony, angle, spread, intensity, grain 0–15%, zone; `Normalize()`
  makes any input valid), `ThemeSerializer` (the `skalda-theme` JSON, validated, 64 KB limit), `ThemePresets`, `Harmony` (offsets, anchor
  re-targeting while dragging, add/remove), `GradientEngine` (palette for light or dark, see below), `ColorWheel` (disc geometry and
  pixels), `Grain` (deterministic noise tile).
- **Palette rules (`GradientEngine.Generate`):** hue is kept; lightness is replaced. Light: 88–97%, chroma soft (relative to what the gamut
  allows, capped). Dark: the order is inverted into 10–22%. Text, secondary text and accent are moved in lightness until every stop gives at
  least 4.5:1; `ThemePalette.Checks` lists the measured ratios. The user's picked colors are never rewritten by a theme switch.
- **View model:** `AppearanceSettings` holds the backdrop kind, tint/luminosity, the two translucency switches, the active `ThemeSpec` and the
  user's saved themes. `SettingsViewModel.Theming.cs` edits them; every change raises `MainViewModel.AppearanceChanged` (live preview), and a
  drag on the wheel writes to disk only on release (`MovePoint(..., commit:false)` then `CommitTheme()`).
- **WinUI:** `Services/SkaldaBackdrop` (a `SystemBackdrop` that hosts `MicaController`/`DesktopAcrylicController` with live tint). `MainWindow.Appearance.cs`
  applies everything: the backdrop (an unsupported one becomes a solid color plus a notice), the gradient layer behind the title bar and sidebar
  (opacity 1 for the frame zone, 0.6 for the workspace zone; in the frame zone `ContentVeil` keeps the page opaque), the grain image (one noise
  bitmap, the slider is its opacity), the sidebar brush and acrylic or solid popups. `Views/ColorWheelView` is the interactive disc.

## Identity, comments and the revision log (schema v2)

**Who is editing** (`Skalda.Core/Identity`, `IIdentityService`): profiles live in `profiles.json` next to `settings.json`
(not in the vault: they belong to the PC user). A profile is *local* (name, nickname, emoji avatar, optional PIN stored as
PBKDF2-SHA256) or *domain* (`DOMAIN\user`, UPN, SID, security groups). Every profile owns an **Ed25519** key pair
(`Ed25519`, RFC 8032 on `BigInteger`, tested against the RFC vectors). The private seed is stored only through
`ISecretProtector` (Windows: `DpapiSecretProtector`, DPAPI/current user). Domain access sits behind `IDomainProvider`
(Windows: `WindowsDomainProvider` — `NetGetJoinInformation`, the Windows token for the current user's SID and groups,
`PrincipalContext.ValidateCredentials` with `Negotiate` for typed credentials; Samba AD works through the same Kerberos/NTLM
calls). Passwords are checked and never stored. Account names and SIDs are parsed by `DomainAccountName` and `SecurityId`.
`Workspace.Author` (`AuthorInfo`: id = profile id or SID, name, `DOMAIN\user`, public key, signing delegate) is set by
`IdentityViewModel` whenever the profile changes and stamps everything below.

**Comments** (`CommentService`, tables `comment_threads`, `comments`, `comment_reactions`): a thread belongs to a block
and optionally to a fragment `[StartOffset, EndOffset)` of its plain text with `QuotedText`. When a block's text changes
(`UpdateBlock`, also undo/redo and restore) `Workspace.ApplyRecorded` calls `OnBlockTextChanged`: `CommentAnchor.Rebase`
treats the edit as one changed region (common prefix and suffix), shifts/stretches/shrinks the fragment, searches the quoted
words again when the edit crosses a border, and marks the thread *detached* if they are gone. Replies nest through
`parent_id`; only the author edits or deletes (a comment with replies stays as a stub); reactions are per user and emoji;
status is Open or Resolved. Comments are not part of Undo.

**Revision log** (`RevisionService`, table `revisions`): `Workspace.Apply` applies operations one by one
(`ApplyRecorded`); `RevisionService.Before/After` read the state of the block around each operation and write a
`RevisionEntry` (Created, Updated, Moved, Deleted, PropertyChanged for page meta / database properties / values,
Commented). States are JSON (`BlockState`). An `Updated` entry by the same author on the same block that follows the
latest entry of the page within `GroupingWindow` (30 s) is merged into it (typing becomes one entry; another block, another
author or a pause starts a new one). Each entry is signed (`skalda-revision-v1` payload: id, page, block, action, author id,
time, SHA-256 of both states); `RevisionService.Verify` reports Valid / Invalid / Unsigned. Restore:
`RestoreBlockVersion` (one block to the state after an entry) and `RestorePageVersion` (the state at a point = the *previous*
state of the first later change of every block; blocks created later go to the trash, deleted ones come back; a
`before-restore` snapshot is taken first). Both are one undoable edit and are logged like any edit. `TextDiff` is a
word-level LCS diff for the viewer.

**UI:** sidebar status button → Settings ▸ Accounts (`AccountsPanel`); page header buttons toggle the right-hand
`CommentsPanel` / `HistoryPanel` (`PageTabViewModel.SidePanel`); `BlockView` shows a badge and a soft background marker on
commented fragments (a background colour only — `RichTextBridge.Read` ignores it) and opens the thread pop-over.

## Diagnostics, themes, starter content (stage 11)

**Log** (`Skalda.Core/Diagnostics/Log`): static, thread-safe, never throws. `App` points it at `<settings dir>\logs` and sets
`Log.Context` (language, theme, backdrop, gradient). Global handlers: `Application.UnhandledException` (logged; kept running and shown
in the error bar unless > 10 errors per minute), `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`. Code that
can fail for outside reasons (directory, files, user content) logs with `Log.Error/Warning` before turning the failure into a message.

**Events and lifetimes:** listeners of the static `L.Service.LanguageChanged` subscribe in `Loaded` and unsubscribe in `Unloaded`
(a window closed after a vault switch must not be called). `LocalizationService` invokes each listener separately and logs a failure.
A view that rebuilds itself creates new elements: an element can have one parent only.

**Theme resources:** `App.xaml` theme dictionaries hold `SkaldaPageBackground` (opaque page and active tab),
`SkaldaInactiveTabBackground(…PointerOver)` and `SkaldaSettingsContentBackground`. Never alias a theme brush with `StaticResource` in a
local dictionary (it freezes the theme at load time). The app starts in the saved theme (`Application.RequestedTheme`), later
switches go to the window root (`RequestedTheme`) and to every dialog (`DialogService` factory); menu/flyout backgrounds are written
per theme dictionary. Material and gradient are chrome only (title bar, sidebar, tab strip, settings menu, popups).

**Starter content** (`Skalda.Core/Content`): `DatabaseKit` (database with a ready first view, or an empty page converted in place),
`StarterTemplates` (six templates built from operations and `DatabaseService`, one undo step each) and `DemoContent` (the "Skalda
examples" section, created in new vaults unless `--no-demo`). Texts come from the dictionaries (`kit.*`, `tpl.*`, `demo.*`).
Covers: `gradient:n` (16), `color:#RRGGBB`, `pattern:<name>` (`CoverPattern`, procedural), `asset:<hash>` (image, `cover_offset`).

## Toolbar geometry (stage 12)

- **One toolbar style** — `Helpers/Toolbar` (`h:Toolbar.Kind="Subtle|Accent|Field"` in XAML, `Toolbar.Subtle(...)` in code):
  32 DIPs high (`Height` = `MinHeight` = `MaxHeight`), centred, 6 DIP corners, transparent at rest with a subtle fill on
  hover (lightweight `ButtonBackground*` resources on the control). The accent action uses `AccentButtonStyle` at the same size.
- **Adaptive database header** — the rules are pure arithmetic in `Skalda.ViewModels/Layout/DatabaseToolbarLayout`
  (`Compute(input, width)` → level 0–5: full, magnifier, icon tools, view overflow `+N`, tools in `…`, second line), unit
  tested. `ResponsiveDatabaseToolbar` (a `Grid`) measures each control's text once, gives every control an explicit width,
  and applies a level in `MeasureOverride` from the width actually offered, never from `ActualWidth` (an element wider than
  its slot is arranged at its own width and clipped, so `ActualWidth` cannot report a shortage). It never asks for more width
  than it is offered.
- **Fixed columns instead of overlap** — the block gutter is a 52 DIP column (two 22 DIP buttons with the 32 DIP minimum
  switched off + 8 DIP gap); database tables have their own handle and selection columns before the properties.
- **Conditional tooltips** — `h:TextTrimmingToolTip.IsEnabled` follows `TextBlock.IsTextTrimmedChanged` and text changes and
  sets the tooltip only while the text is cut off. `DbUi.Text` enables it for every trimmed database text.
- **Checks** — the in-app layout audit (`--audit-out`) treats the hover gutter as visible; `LayoutOverlapUiTests` reads
  `BoundingRectangle`s through UI Automation at several window widths.

## People, saving and motion (stage 12)

- **A vault per person** — `Skalda.Core/Storage/ProfileVaultRouter` maps a profile to a key (`guest`, `local_<id>`,
  `domain_<DOMAIN>_<user>`) and a folder under `<vault parent>\Users` (sanitized; bindings in `settings\vaults.json`; the
  pre-existing vault goes to the first person who signs in). `Skalda.ViewModels/UserVaultResolver` adds the settings file
  (`settings\users\<folder>\settings.json`, copied from the shared one the first time; nobody signed in uses the shared
  file). `App` opens the window for the current person; `IdentityViewModel.Reload` detects a change of person and
  `MainViewModel.UserSwitchRequested` makes `App` open the new person's window and close the old one (dispose = auto-save
  flush + `wal_checkpoint(TRUNCATE)`). `profiles.json` (identities) stays shared next to the settings.
- **Directory** — `IDomainProvider.Lookup` (default: null) refreshes a known account; `DomainUser.Details/Photo/SystemGroups`;
  `UserProfile.Directory` caches the answer; `GroupClassifier` splits groups from logon tokens; `IdentityService` serializes
  profile writes (sign-ins and refreshes run on worker threads). Avatars live in `avatars/<profile id>/` next to profiles.json
  (`photo-256.png`, `photo-64.png`, `directory.jpg`).
- **Emoji** — `EmojiCatalog` reads embedded gzip JSON built by `tools/build-emoji.py` (Unicode emoji-test + CLDR annotations).
- **Auto-save** — `Skalda.Core/Saving/AutoSaveCoordinator` (debounce 350 ms, max wait 2 s, `FlushNow`, `ReportSaved`, states)
  with an `ISaveScheduler`: `SyncContextSaveScheduler` posts to the UI thread; tests use `ManualSaveScheduler`. Owned by
  `MainViewModel.AutoSave`; tabs register their editor buffer and title; the profile editor registers its card.
- **Motion** — `Services/AnimationConfigService` (speed multiplier, Windows animation setting) and `Helpers/Motion` (Enter, Pop,
  SlideFromX, EnableImplicitOffset on `ElementCompositionPreview` visuals). Every helper is a no-op when the multiplier is 0.

## Surfaces (stage 13)

- **Work-area sheet** — `MainWindow.Surface` styles the TabView's `TabContentPresenter` (corners, stroke, `ThemeShadow` with
  `ShadowReceiver` as receiver, rounded composition clip) and paints it with the selected page's colour.
- **Page layers** — `PageView`: fixed top bar; `PageBody` (clipped) holds `CoverArea` (bottom layer, parallax via
  `GetScrollViewerManipulationPropertySet` + `ExpressionAnimation`) and the `Scroller` with `CoverSpacer` (transparent window on
  the cover, cover actions) and `ContentSheet` (`SheetSurface` rounded background as its own layer so the icon is never
  clipped). `PaperLayer` sits over the page, not hit-testable.
- **Page colours** — `Skalda.Core/Theming/PageColors.Adapt(value, dark)` → `PagePalette` (background, text, secondary,
  inactive-tab tint, strip). Stored in `pages.background` (schema v3). Tabs: per-item resources
  (`TabViewItemHeaderBackground*`) + a RequestedTheme flip to re-resolve the visual-state brushes.
- **Transparency off** — `AppearanceSettings.DisableTransparency`: `ApplyBackdrop` forces Solid, popup and sidebar brushes are
  solid, tabs get opaque tints; `SettingsViewModel.TransparencyAllowed` disables the Experimental controls.
- **Sidebar plates** — `SidebarViewModel.UpdateGroups` sets `PageNodeViewModel.GroupPosition`; `Bind.Group*` map it to the
  `TreeViewItem` background, stroke, corners and margins (template `TemplateBinding`s); presenter margin `4,0` so rows touch.

## Alpha shell, page links and motion (stage 15)

- **One page surface brush** — `Helpers/PageSurface.Active` (also the app resource `ActivePageSurfaceBrush`) is the only brush of
  the selected tab's fill, the sheet, `PageView.PageRoot` / `SheetSurface` and the empty state; `ApplySheetColour` sets its colour
  from the selected page's palette and the window's actual theme. Tabs keep `TabViewItemHeaderBackground` transparent (the
  template draws it over the selected fill) and carry the inactive tint as their own `Background`. `TabPaper` continues the
  page's paper over the active tab. `UpdateTabGeometry`: the first tab flush with the sheet (measured shift of the tab list),
  its selected margin `0,0,-1,1`, its fill's outer curve clipped, sheet corners `0,8,8,8` while it is active.
- **Right-hand grid** — `Helpers/ShellGrid.Slot` = one caption button (`AppWindow.TitleBar.RightInset / 3`). Undo / Redo columns
  and the page actions' slots and right padding follow it.
- **Page links** — `Core/Model/PageLinks` (`skalda://page/<id>`, `TargetOf(link_to_page)`), the `links` table indexes mention spans
  and `link_to_page` blocks. The editor shows mention text as icon + current title (`PageEditorViewModel.LiveMentions`, recomputed on
  each refresh, so renames update every link), opens links with `OpenPageLink(id, newTab)` (`MainViewModel.NavigateCurrentTab` or
  `OpenPage`). `PageTabViewModel.Backlinks` lists linking pages. Picker triggers: `/`, `@`, `[[` (`InlinePickerViewModel.Trigger`).
- **Heading spacing** — `PageMeta.HeadingSpacing` (`pages.heading_spacing`, schema v4) → `HeadingSpacing.Gap(level)` →
  `BlockViewModel.HeadingGap` → the block's top margin.
- **Motion** — `Helpers/Motion`: springs (damping 0.8, ω = 2π / 0.25 s, scaled by `AnimationConfigService`). Anything that takes
  clicks moves through XAML `TranslateTransform` / `ScaleTransform` key frames sampled from the spring (`SpringFrom`, `Grow`,
  `ShrinkOut`, `Enter`); decorative elements use composition `SpringVector3NaturalMotionAnimation` (`Pop`, `SlideFromX`); fades
  stay on the composition thread (`FadeIn`, `FadeTo`, `FadeOutThen`); overlays use `Motion.Overlay` (visibility managed in code).

## Light, cover continuity, motion tempo (stage 17)

- **Plates and light** — theme tokens `SkaldaPlateFill` / `SkaldaPlateFillHover` / `SkaldaPlateStroke` (App.xaml) for every sidebar plate and
  `Toolbar.Kind="Plate"` buttons; `Toolbar.CalmFocus` gives buttons and tabs a 1.5 DIP focus line (`SystemControlFocusVisual*` overridden).
  Tabs: no outline, `SkaldaTabHighlight` (top highlight) and `TabShadowSpecs` (contact shadow) in `MainWindow.Surface.cs`.
- **Cover continuity** — `Core/Theming/CoverGeometry` (one layout over the cover box extended up by the tab's height) used by
  `Helpers/CoverPaint` for the page (`PageView.UpdateCover` / `LayoutCover`) and the tab (`MainWindow.TabCover.PlaceTabCover`, including
  the template's selected fill). `HeaderPlates` holds the top bar plates' scrim (AA over any cover).
- **Sheet corner** — `MainWindow.SheetCorners` (0, 8, 8, 8) with a per-corner `RectangleClip`.
- **Tab scroll** — `MainWindow.TabScroll.cs` replaces WinUI's two end buttons with one ◂ ▸ pair before +.
- **Motion** — `Core/Theming/MotionTokens` (presets, one base time, the decelerate curve) → `AnimationConfigService` presets →
  `Helpers/Motion` (`Present`, `Overlay` on the composition thread with a scoped-batch exit, `Prewarm` for the overlays).
## Covers on tabs, session, Markdown (stage 16)

- **Tab cover** — `MainWindow.TabCover.cs` puts a layer (fill / veil / scrim) at the bottom of each tab's `TabContainer`; the tone and the
  legible text colour come from `Core/Theming/CoverTone.cs` (`CoverToneAnalyzer`, `TabCoverStyles`, AA 4.5:1 against the worst
  percentile after the veil). Pictures are measured once per SHA-256.
- **Session** — `Core/Session`: `SessionState` (per vault: tabs with scroll / caret block, active tab, expanded, sidebar, database
  views; the window), `SessionStateStore` (`session.json` next to the person's `settings.json`, atomic write-through), `Debouncer`
  (600 ms). `MainViewModel.RequestSessionSave()` is called by everything that belongs to the session; restore is gated by
  `AppSettings.RestoreSession`. `PageView` restores the scroll after layout; `MainWindow` restores the window with
  `WindowGeometry.FitInto`.
- **Markdown** — `Core/Markdown`: `Frontmatter`, `MarkdownImportService` (files / folder trees → pages, links and wiki links → mentions,
  pictures → assets), `MarkdownExportService` (clean `.md` tree + `assets/`). Both reuse `NotionMarkdown` (parser) and the operation
  pipeline (one undo step per import).
- **Footer plate** — `Helpers/CardGrid` (a `Grid` with an automation peer) around the four footer buttons, morphed by
  `Motion.SpringSize`.

## Performance and safety rules

- **Big content is virtualized or paged** (measured in Stage 7 on a vault with a 2,000-block page, a
  5,000-row database and 1,000 pages):
  - The block list is an `ItemsRepeater` inside the page's `ScrollViewer`; a block view is never reused for
    another block (`BlockElementFactory`). Before a caret request is applied, `Realize` builds the view of
    its top-level block.
  - The page tree gets the remaining sidebar height and scrolls itself (inside a `StackPanel` a `TreeView`
    measures every node).
  - Table, board, gallery and list show `DatabaseViewModel.RowPageSize` (50) rows per list with a "Load more"
    line. Counts and calculations always cover all rows. Text and date cells are plain buttons that turn into
    a text box or date picker on click.
- **Refresh only what changed:** `MainViewModel.CurrentChange` is set while views refresh after a commit.
  `DatabaseViewModel.IsAffectedBy` skips the query for changes elsewhere (rows, schema and relations/rollups
  are always treated as affecting). `PageEditorViewModel.Refresh` reads the page content in one query.
- **Files from outside are untrusted:** zip imports are capped (`ZipLimits`: 16 GB unpacked, 500,000 entries,
  checked before and while extracting) and unsafe paths are skipped. Attachments that Windows would run
  (`SafeOpen`: exe, scripts, shortcuts, installers, macro documentsвЂ¦) are shown in Explorer, never launched.
- **Accessibility:** `AccessibilityTests` walks the live UI and fails if a button, checkbox, combo box, text
  box or tab has no name. Give new controls an `AutomationProperties.Name`.

## Build and run

```powershell
dotnet build Skalda.sln
dotnet test Skalda.sln
dotnet publish src/Skalda.UI.WinUI -c Release -o dist/Skalda
```

Release (needs git, GitHub CLI and a GitHub sign-in; the script installs/asks for what is missing):

```powershell
.\scripts\release-milestone.ps1 -Version 0.1.0-pre-alpha.1            # build, test, package, installer, tag, push, GitHub release
.\scripts\release-milestone.ps1 -NoPublish                            # build and package only, git untouched
```

It always refreshes `dist\Skalda.Setup-v<version>-win-x64.exe` and `dist\latest\Skalda.Setup.exe`. The installer is a web
bootstrapper: it downloads `Skalda-v<version>-win-x64.zip` from the release and checks its SHA-256.

## P2P Wire Protocol (`P2PProtocol.cs`, Android-Compatible)

- **Transport & Auth:** TLS 1.2/1.3 + WebSocket (`subProtocol: "skalda-p2p"`, max frame `8 MiB`), JSON camelCase envelopes (`{ type, corr, payload }`), mutual Ed25519 challenge-response (`HandshakeHello` → `HandshakeChallenge` → `HandshakeProof` → `HandshakeComplete`).
- **QR Pairing URI:** `skalda-p2p://connect?host=<ip>&port=<port>&fp=<sha256_fp>&section=<pageId>&name=<title>`
- **CRDT & Presence:** `CrdtOperations (20)`, `CrdtSnapshotRequest (21)`, `CrdtSnapshotResponse (22)`, `PresenceUpdate (30)`. `CrdtOpKind.PageMetaUpdate (10)` carries `{ metaKey: "title"|"icon"|"cover", metaValue }`.
- **Remote Sections & Local Fork (`v0.2.1-alpha.1`):**
  - `SectionTreeSync (23)`: `{ sectionPageId, sectionTitle, hostPeerId, hostDisplayName, hostMachineName, accessLevel, pages: [{ pageId, parentPageId, title, icon, cover, sortKey, isDatabase }] }`
  - `SectionForkRequest (24)`: `{ pageId, includeSubpages }`
  - `SectionForkResponse (25)`: `{ rootPageId, found, pages, blocks, dbProperties, dbViews, dbValues, assetHashes, error }` followed by `ChunkManifestRequest (40)` / `ChunkDataRequest (42)` for missing SHA-256 assets.
