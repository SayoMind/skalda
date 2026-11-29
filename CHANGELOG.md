# Changelog

All notable changes to Skalda. The format follows [Keep a Changelog](https://keepachangelog.com/);
versions follow [Semantic Versioning](https://semver.org/).

Skalda is developed with AI assistance. It is public alpha software: keep regular backups of your notes.

## [0.1.0-alpha.1] - 2026-11-29

*First Public Alpha — Developed with AI assistance.*

### Added
- **Local-first block workspace (`Skalda.Core`, `Skalda.ViewModels`, `Skalda.UI.WinUI`):** Native WinUI 3 on .NET 10 LTS with local SQLite + FTS5 (`skalda.db`), fractional-index block ordering, rich text, headings, lists, checklists, toggles, callouts, runnable code blocks, synced blocks, columns, equations, and `/` / `+` block insertion.
- **Databases (6 views) & formula engine:** Table, Board, Gallery, List, Calendar, and Timeline views with typed properties, relations, rollups, Notion-compatible formulas, filters, sorting, grouping, and standalone import/export (`.skaldadb.zip`, Notion `.zip`, CSV, JSON, Excel `.xlsx`).
- **Fast navigation, search & history:** Instant LRU-cached tab switching (`PageHost`), collapsible sidebar tree, favorites, backlinks (`skalda://`), version snapshots, trash restore, and FTS5 full-text search (`Ctrl+P` / `Ctrl+K`).
- **Visual craft & adaptive theming:** Light and Dark themes, OKLCH page palettes and gradient themes, WCAG 2.1 `AdaptiveContrastEngine`, paper texture, no-transparency mode, Fluent 2 edge-proximity overlay scrollbars, and adaptive layout from 720p to 8K/16K.
- **Local & SMB/NAS storage:** Chunk-indexed local asset store (`AssetChunker`) plus optional SMB/Samba network share support with local WAL caching and distributed locking (`.skalda.lock`).
- **12-language localization:** English, Русский, 简体中文, Español, Deutsch, Français, 日本語, 한국어, Português (Brasil), العربية (RTL), Türkçe, and Italiano.
- **Brand identity & Windows installer (`Skalda.Setup`):** Geometric Skalda monogram (`assets/branding/`), multi-layer `Skalda.ico`, per-user web bootstrapper (`Skalda.Setup-v0.1.0-alpha.1-win-x64.exe`), portable archive (`Skalda-v0.1.0-alpha.1-win-x64.zip`), deterministic Release builds, MIT `LICENSE`, and `THIRD-PARTY-NOTICES.md`.
