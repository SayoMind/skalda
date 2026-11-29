<p align="left">
  <img src="assets/branding/skalda-icon.svg" width="72" height="72" alt="Skalda" />
</p>

# Skalda

A **local-first, offline** workspace for notes, knowledge bases, and databases on Windows — blocks, six database views (table, board, gallery, list, calendar, timeline), full-text search, trash, undo/redo, and Notion/Markdown/CSV/Excel import & export.
Built with native WinUI 3 on .NET 10 LTS and local SQLite + FTS5; your workspace is a plain folder you can copy, sync over SMB/NAS, or back up anytime.

> **Status: Public Alpha (`v0.2.0-alpha.1`).** Skalda is under active development. Expect rough edges and keep regular backups of your notes (e.g. via the built-in `.skalda.zip` backup in Settings).
>
> **AI-Assisted Development Disclosure:** Skalda is developed with AI assistance. The codebase is verified by an extensive automated test suite rather than a traditional line-by-line human review team. Interface translations were produced with AI assistance and have not been reviewed by native speakers. There is currently no code signing (Windows SmartScreen may show a warning on the installer) and no auto-updater.

## System Requirements

- **OS:** Windows 10 (1809+) or Windows 11, x64
- **Runtime:** None required (the app is self-contained and unpackaged)

## Installation

### Option 1: Installer (Recommended)
1. Open the [Releases](../../releases) page and download **`Skalda.Setup-v0.2.0-alpha.1-win-x64.exe`**.
2. Run the installer and choose an install folder (default: `%LOCALAPPDATA%\Programs\Skalda`). No administrator rights are required.
3. The installer downloads the application package from the same release and verifies its SHA-256 checksum before installing.
4. Uninstall anytime via *Settings → Apps*; your vault folders and notes are never deleted.

### Option 2: Portable
1. Download **`Skalda-v0.2.0-alpha.1-win-x64.zip`** and **`SHA256SUMS.txt`** from the [Releases](../../releases) page.
2. Verify the SHA-256 checksum, extract the archive to any folder, and run `Skalda.exe`.

## Key Features

- **Block Editor:** Rich text, headings, lists, checklists, toggles, callouts, code blocks (with runnable snippets), synced blocks, columns, equations, and instant `/` or `+` block insertion.
- **Databases (6 Views):** Table, Board, Gallery, List, Calendar, and Timeline with formulas, relations, rollups, filters, sorting, grouping, and standalone export/import (`.skaldadb.zip`, `.zip`, CSV, JSON, Excel `.xlsx`).
- **Fast Navigation & Search:** Instant cached tab switching, collapsible sidebar tree, favorites, backlinks, version snapshots, trash restore, and FTS5 full-text search (`Ctrl+P` / `Ctrl+K`).
- **Customization & Accessibility:** Light and Dark themes, OKLCH page palettes and gradient themes, WCAG 2.1 adaptive contrast (`AdaptiveContrastEngine`), paper texture, no-transparency mode, and adaptive layout from 720p to 8K/16K.
- **12 Interface Languages:** English, Русский, 简体中文, Español, Deutsch, Français, 日本語, 한국어, Português (Brasil), العربية (with RTL layout), Türkçe, and Italiano.
- **Local, SMB/NAS & LAN P2P Collaboration:** Local SQLite + chunk-indexed assets, optional SMB/Samba vault support, and encrypted LAN peer-to-peer co-editing (mDNS + direct `IP:Port`, Ed25519/AD auth, CRDT sync, live Presence, SHA-256 chunk transfer, and Windows Firewall integration).

## Build from Source

Requires **.NET 10 SDK** and Windows:

```powershell
dotnet build Skalda.sln -c Release
dotnet test tests/Skalda.Core.Tests -c Release
dotnet test tests/Skalda.ViewModels.Tests -c Release
dotnet test tests/Skalda.Setup.Tests -c Release
dotnet test tests/Skalda.UI.Tests -c Release      # drives the real app: needs an unlocked desktop, leave mouse/keyboard alone
dotnet publish src/Skalda.UI.WinUI -c Release -o dist/Skalda
.\scripts\release-milestone.ps1 -NoPublish      # package + installer into .\dist
```

See [ARCHITECTURE.md](ARCHITECTURE.md) for architecture details, [PROGRESS.md](PROGRESS.md) for development history, [CHANGELOG.md](CHANGELOG.md) for release notes, [LICENSE](LICENSE) for the MIT license, and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party library notices.
