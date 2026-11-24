# Changelog

All notable changes to Kerno. The format follows [Keep a Changelog](https://keepachangelog.com/);
versions follow [Semantic Versioning](https://semver.org/) (pre-releases are `-pre-alpha.N`).

Kerno is developed with the help of AI (Claude). It is pre-alpha software: keep backups of your notes.

## [0.2.0-pre-alpha.2] - 2026-11-24

Appearance & Themes grows into a real theming system: Windows 11 materials and a Zen-style color gradient that stays
readable in both the light and the dark theme.

### Added
- **Window materials** (Settings ▸ Appearance & Themes): Mica, Mica Alt, Acrylic and Solid, through the Windows App SDK
  system backdrop controllers (`MicaController`, `DesktopAcrylicController`) with `IsSupported()` checks. A system that
  cannot show the chosen material gets a solid color and a notice. Sliders for tint and luminosity opacity update the
  window live. Separate switches make the sidebar and the menus, flyouts and modal panels translucent (acrylic) or solid.
- **Gradient theme in the style of Zen Browser:** a native color wheel (a bitmap plus draggable points, no third-party
  library). Click to place up to three points, drag them, nudge with the arrow keys, add or remove with + / −, type exact
  HEX codes. Harmony modes: Analogous, Complementary, Split-complementary, Triadic and Custom (free). Sliders for angle,
  distribution of the middle color, intensity and grain (0–15%, procedural noise). The gradient can cover the window
  frame and sidebar only, or softly the whole workspace. Eight presets; save your own themes; export and import them as
  JSON (`kerno-theme` files are validated and size-limited before use).
- **Perceptual color engine** (`Kerno.Core.Theming`, OKLCH): in the light theme the gradient stops are held at 88–97%
  lightness with soft chroma; in the dark theme the same palette is inverted into 10–22% lightness with the hue kept.
  Text, secondary text and accent colors are pushed to WCAG AA (4.5:1) on every stop, and the settings page shows a live
  light/dark preview with the measured contrast.
- 88 new tests (72 Core, 13 view-model, 3 UI): OKLCH/sRGB conversion against reference values, gamut mapping, WCAG contrast, harmony offsets, lightness
  bands and hue preservation, contrast on every preset, color wheel geometry, grain, theme JSON, and the settings logic.

### Changed
- The base theme (System / Light / Dark) is unchanged and combines with the gradient; the Mica backdrop is now chosen from
  settings instead of being fixed.

### Known limitations
- The app keeps Windows' own text colors on top of the gradient (the lightness bands guarantee 4.5:1 for them; a test
  checks every preset). The generated text and accent colors are shown in the preview, not applied to every control.
- The grain is one 1024×1024 noise bitmap stretched over the window, so on very large windows it is softer than at 1:1.
- `SystemBackdropElement` is not used: translucent panels use the in-app `AcrylicBrush`, and the sidebar lets the window
  backdrop show through.
- New interface texts are translated into Russian; the other ten languages show the English text until they are translated.
- Not checked by hand on a machine without Mica/Acrylic support; the fallback logic follows the controllers' `IsSupported()`.

## [0.1.0-pre-alpha.1] - 2026-11-24

First pre-release with an installer. Builds on the `v0.0.1-mvp` feature set (block editor, six database views,
Notion import/export) and adds a settings hub, a full interface translation, adaptive layouts and a web installer.

### Added
- **Settings hub** (sidebar button or `Ctrl+,`; `Esc` closes it) with eight categories: General & Language, Appearance &
  Themes, Accounts & Domain, Storage & Backups, LAN Collaboration, Calendars & Notifications, AI Assistant, About & Licenses.
  Every change is saved to `%LOCALAPPDATA%\Kerno\settings.json` at once and applied at once; open tabs are never touched.
  It opens over the window, so nothing is lost.
- **Real, working settings:** interface language, theme, interface density, text-column width limit, sidebar state,
  backup now / automatic backup on start (interval and retention), backup folder, open or create a vault, imports.
- **Settings that only store preferences for later:** accounts and domain, LAN collaboration, calendar and notifications,
  AI assistant. These features do not exist yet; the page says so, and nothing is ever sent anywhere.
- **Localization** (`ILocalizationService` in `Kerno.Core`): 12 languages — Russian, English, Chinese (Simplified), Spanish,
  German, French, Japanese, Korean, Portuguese (Brazil), Arabic, Turkish, Italian. 489 strings each, CLDR plural rules
  (for example 1 страница / 2 страницы / 5 страниц; Arabic has six forms), dates and numbers in the language's format,
  language picker with search, automatic detection of the system language, instant switching without restart.
- **Right-to-left:** Arabic mirrors the whole layout (sidebar on the right, text direction, splitter).
- **Adaptive layout** (`AdaptiveLayoutManager`): Compact / Standard / Expanded / Ultra from the window size in DIPs, so
  Windows scaling 100–400% is accounted for. Compact (1280×720 and smaller): the sidebar floats over the page, database
  toolbars collapse into an overflow menu, the first table column stays visible while scrolling sideways, column blocks
  stack when narrow. Large screens: page text column is limited (switchable; pages set to *Full width* ignore it), and
  windows that are huge in DIPs (8K/16K at low scaling) are magnified so nothing is microscopic.
- Every clickable control is at least 32×32; the title-bar logo is a vector path.
- **Installer** `Kerno.Setup.exe` (about 47 MB, one file, runs on a clean Windows): downloads `Kerno-v<version>-win-x64.zip`
  from the GitHub release, checks its SHA-256, installs per user (no administrator rights) into a folder you choose,
  creates desktop and Start-menu shortcuts and an "Apps & features" entry, and uninstalls without touching your notes.
  Also scriptable: `--silent --dir … --payload …`.
- `scripts/release-milestone.ps1`: build, test, package, installer, tag, push and GitHub release in one go; always
  refreshes both `dist/Kerno.Setup-v<version>-win-x64.exe` and `dist/latest/Kerno.Setup.exe`.
- Tests: dictionary consistency for all 12 languages, plural rules, no hard-coded UI text (XAML and view models),
  settings, backups, layout breakpoints, installer engine; UI tests for the settings hub and a layout audit at
  1024×600 … 15360×8640 (DPI 100–400%) that checks text clipping, overlap, off-screen controls and click-target size.

### Changed
- The initial window is 1440×900 DIPs (limited to 95% of the work area) so the sidebar is docked on normal screens.
- The Import / Open vault / Theme items moved from the old Settings flyout into the hub.
- The import summary uses plural forms ("Imported 1 page, 1 database, 2 rows, 2 files.").
- The tab strip's "+" button is Kerno's own (the built-in one was smaller than 32×32).

### Known limitations
- The 7680×4320 and 15360×8640 layouts are *simulated*: the app lays itself out at that many device-independent pixels
  inside a normal window and a visual-tree audit checks the result. It was not run on a physical 8K/16K display.
- Raw system messages inside error texts (for example an exception from the file system) are shown as the system gives them.
- Undo-history labels are internal and stay in English; user-created content (page titles, database names) is never translated.
- Translations were written with AI assistance and have not been reviewed by native speakers.
- No code signing: Windows SmartScreen may warn about `Kerno.Setup.exe`.
- Accounts, LAN collaboration, calendars/reminders and the AI assistant are placeholders (preferences only).
- Fixed-name `releases/latest/download/Kerno.Setup.exe` does not work for pre-releases (GitHub skips them); use the
  versioned asset, or `dist/latest/Kerno.Setup.exe` from a local build.

## [0.0.1-mvp] - 2026-11-23

Offline block editor, six database views (table, board, gallery, list, calendar, timeline), Notion import/export,
full-text search, trash, undo/redo, portable build in `dist/Kerno`.
