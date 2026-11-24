# Kerno

A **local-first, offline** workspace for notes and databases on Windows — blocks, six database views
(table, board, gallery, list, calendar, timeline), full-text search, trash, undo/redo, and Notion import/export.
Native WinUI 3 on .NET 10; your notes are a plain folder (SQLite + files) that you can copy and back up.

> **Status: pre-alpha (`v0.1.0-pre-alpha.1`).** Expect rough edges and keep backups of your notes.
>
> **Kerno is developed with the help of AI ([Claude](https://claude.com/claude-code)).** The code is verified by an automated
> test suite, not line by line by a team of humans. Translations were written with AI assistance and are not reviewed by
> native speakers. There is no license file yet, no code signing (Windows SmartScreen may warn about the installer), and no
> auto-update.

## Install

1. Open the [latest release](../../releases) and download **`Kerno.Setup-v…-win-x64.exe`** (about 47 MB).
2. Run it, choose a folder (default `%LOCALAPPDATA%\Programs\Kerno`), install. No administrator rights are needed.

The installer downloads the app package from the same release and checks its SHA-256 before installing. Uninstall from
*Settings → Apps*; your notes are never touched. Requires Windows 10 1809 or newer, x64.

## Features

- Block editor, databases with six views, formulas, relations and rollups, Notion export import, Markdown/CSV/HTML export.
- **12 interface languages** (English, Русский, 简体中文, Español, Deutsch, Français, 日本語, 한국어, Português (Brasil),
  العربية with right-to-left layout, Türkçe, Italiano) with proper plural forms; switching is instant and keeps your tabs.
- **Settings hub** (`Ctrl+,`): language, theme, density, text width, backups (manual and automatic), vaults.
  Accounts, LAN collaboration, reminders and the AI assistant only store preferences for now — those features do not exist yet.
- **Adaptive layout** from 1024×600 to 8K/16K at any Windows scaling (see `ARCHITECTURE.md`).

## Build

```powershell
dotnet build Kerno.sln
dotnet test tests/Kerno.Core.Tests
dotnet test tests/Kerno.ViewModels.Tests
dotnet test tests/Kerno.Setup.Tests
dotnet test tests/Kerno.UI.Tests      # drives the real app: needs an unlocked desktop, leave the mouse and keyboard alone
dotnet publish src/Kerno.UI.WinUI -c Release -o dist/Kerno
.\scripts\release-milestone.ps1 -NoPublish   # package + installer into .\dist
```

Needs the .NET SDK 10 and Windows. See `ARCHITECTURE.md` for the design and `PROGRESS.md` for the history;
`CHANGELOG.md` lists releases.
