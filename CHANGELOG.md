# Changelog

All notable changes to Skalda. The format follows [Keep a Changelog](https://keepachangelog.com/);
versions follow [Semantic Versioning](https://semver.org/).

Skalda is developed with AI assistance. It is public alpha software: keep regular backups of your notes.

## [0.2.0-alpha.1] - 2026-11-29

*Public Alpha — Developed with AI assistance.*

### Added
- **Design System (`DESIGN_SYSTEM.md`):** Documented all Skalda layout (`ShellOuterGap`, `36×36` shell slots, `32 DIP` toolbar controls, `68–210 DIP` wheel-scroll tabs), `AdaptiveContrastEngine` (WCAG AA + OKLCH), matte surface, timerless hover, GPU motion, LRU `PageView` pool, and 12-language localization invariants, enforced in `GEMINI.md`.
- **LAN Peer-to-Peer Collaboration (`Skalda.Core.P2P`):**
  - Automatic LAN peer discovery via mDNS / DNS-SD (`_skalda-p2p._tcp.local`, UDP `5353`) plus direct `IP:Port` connections for segmented VLANs.
  - Encrypted TLS + WebSocket transport with mutual **Ed25519** challenge-response authentication and AD domain/group verification (anonymous P2P strictly prohibited).
  - Section-level sharing (`ShareDialog` in page `⋯` menu and workspace tree context menu) with manual approval popups (`Allow Edit` / `Read-Only` / `Decline`) or AD domain/security group auto-admission, plus instant `Kick / Revoke` and protocol-level `ReadOnly` enforcement.
  - Operational CRDT (`Skalda.Core.P2P.Crdt`) with vector clocks, Lamport timestamps, and RGA concurrent text editing (zero echo loops, local caret preservation, and real author attribution in `RevisionEntry`).
  - Live Presence avatar stack in the breadcrumb header row (left of `PageActionsPlate`) with `AdaptiveContrastEngine` WCAG AA (`>= 4.5:1`) contrast-safe badges.
  - SHA-256 content-addressed P2P asset chunk transfer (`P2PChunkSyncService`) with per-chunk and full-file verification.
- **Native Windows Firewall Integration (`WindowsFirewallCoordinator`):** COM `HNetCfg.FwPolicy2` integration scoping `Inbound` rules strictly to `Private` and `Domain` profiles (never `Public`), with installer checkbox + uninstall cleanup (`Skalda.Setup`) and one-click `--configure-firewall` UAC elevation + admin parameter copy in Portable mode.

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
