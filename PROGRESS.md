# Skalda — Progress Log

Update after every sub-stage. Newest entries at the top of each stage.

## Status

| Stage | State |
|---|---|
| 1. Environment audit and skeleton | ✅ Done (2026-11-23) |
| 2. Core data layer (`Skalda.Core`) | ✅ Done (2026-11-23): 2a storage, 2b databases, 2c formulas |
| 3. WinUI shell | ✅ Done (2026-11-23) |
| 4. Block editor | ✅ Done (2026-11-23) |
| 5. Database UI (6 views) | ✅ Done (2026-11-23) |
| 6. Notion compatibility | ✅ Done (2026-11-23) |
| 7. Test, audit, release build in `./dist` | ✅ Done (2026-11-23) |
| 8. Settings hub, 12-language i18n, adaptive layout, installer (`v0.1.0-pre-alpha.1`) | ✅ Done (2026-11-24) |
| 9. Window materials and gradient themes in OKLCH (`v0.2.0-pre-alpha.2`) | ✅ Done (2026-11-24) |
| 10. Identity (local + Samba/Windows AD), comments, revision history (`v0.3.0-pre-alpha.3`) | ✅ Done (2026-11-24) |
| 11. Audit: logging, crash fixes, themes, layout, databases/templates/examples (`v0.3.1-pre-alpha.4`) | ✅ Done (2026-11-24) |
| 12. UI geometry, per-user vaults, Windows 11 account switcher, profile editor, autosave, animations, 12 languages | ✅ Done (2026-11-24) |
| 13. Visual polish: floating work area, cover layering, paper texture, page colours and tabs, sidebar plates, no-transparency mode | ✅ Done (2026-11-24) |
| 14. One title strip, seamless tab, rail sidebar, runnable code blocks, one icon set, pointer/hit-test fix (`v0.4.2-pre-alpha.7`) | ✅ Done (2026-11-24) |
| 15. Alpha polish: active tab = page brush, right grid, page links and backlinks, heading spacing, springs (`v0.4.0-alpha.1`) | ✅ Done (2026-11-25) |
| 16. Covers on tabs, session restore, Markdown import/export, sidebar footer plate, stable settings tests (`v0.5.0-alpha.1`) | ✅ Done (2026-11-25) |
| 17. Natural light on tabs and sidebar, cover up to the tab, square sheet corner, centred rail, save / cover icons, one fast motion tempo (`v0.5.1-alpha.1`) | ✅ Done (2026-11-25) |
| 18. Hybrid storage (`IWorkspaceStorageProvider`: local chunk indexing + SMB/Samba cache/lock) & standalone database transfer (`DatabaseTransferService` + Excel/Files) (`v0.6.0-alpha.1`) | ✅ Done (2026-11-25) |
| 19. Post-Stage-4 UI/UX craft polish: continuous paper texture, stable `+` gutter hover, right-grid `×` alignment + custom PathIcon caption buttons, unified appearance flyout, compact sidebar, 68 DIP wheel-scroll tabs, borderless adaptive breadcrumbs (`v0.6.1`) | ✅ Done (2026-11-26) |
| 20. Light theme & live contrast sync, full top-bar Zen theme, search button redesign, vertical scrollable cover actions under `□`, collapsed rail centering & matte plates, `4/8/12 DIP` spacing audit, inline wrong-password dialog (`v0.6.2`) | ✅ Done (2026-11-26) |
| 21. Matte glare-free `SidebarFooterCard` (`ΔRGB <= 1`), `8 DIP` symmetric `SidebarTogglePlate` top inset, `ΔX = 0` flush first tab/cover/`ContentSheet`, unified `TitleRightPlate` header pill (`Undo`/`Redo`/caption buttons) & Windows 11 Snap Layouts (`v0.6.3`) | ✅ Done (2026-11-26) |
| 22. Unified `ShellOuterGap` (`8 DIP`), `AdaptiveContrastEngine` (WCAG + OKLCH), timerless cursor-bounds hover, `+` light-dismiss, centered hover cover actions, uniform uncolored/no-scrim tabs, `OverlayScrollBar`, HSV/HEX/RGB picker, Zen Settings sync & animated sidebar (`v0.6.4`) | ✅ Done (2026-11-26) |
| 23. Short tab title visibility (`kzkz`), isolated coverless active tab fill, shadow-free left `ShellOuterGap` with `1 DIP` adaptive sheet contour & `AdaptiveContrastEngine` contrast on `Add icon` / `Add cover` (`v0.6.5`) | ✅ Done (2026-11-26) |
| 24. Deep UI/Core performance optimization (LRU `PageView` pool, `LayoutUpdated` removal, LRU cover decode cache, memoized `AdaptiveContrastEngine`, `O(1)` sidebar sync), legal/privacy audit (`LICENSE`, `THIRD-PARTY-NOTICES.md`, deterministic Release `PathMap`) | ✅ Done (2026-11-29) |
| 25. Full rebrand to **Skalda**, AI-model mention cleanup, new geometric Skalda logo (`skalda-icon.svg` / `Skalda.ico`), zero-leak audit, GitHub repo rename & first public alpha (`v0.1.0-alpha.1`) | ✅ Done (2026-11-29) |
| 26. `DESIGN_SYSTEM.md`, Stage 5 LAN P2P collaboration (mDNS, TLS+Ed25519, CRDT, Presence, SHA-256 chunk sync, Windows Firewall integration) (`v0.2.0-alpha.1`) | ✅ Done (2026-11-29) |
| 27. P2P profile auth fix, `ShareDialog` title fix, borderless `ContentSheet`, flush first tab (`ΔX=0`), Wi-Fi/Hotspot/QR/Nearby Share, live `CrdtWorkspaceBridge` + Presence, Remote Pages + Save Local Copy, `P2PRealNetworkE2ETests` (`v0.2.1-alpha.1`) | ✅ Done (2026-11-29) |
| 28. Monolithic `SidebarRoot` & 3-layer Z-order, unified `ShellCornerRadius = 10 DIP`, OKLCH tonal plates, custom `TabViewItem` spine (`ΔX=0`, zero corner triangles), responsive DB view bar, `PaperLayer` clip crash fix & P2P CRDT race fixes (`v0.2.2-alpha.1`) | ✅ Done (2026-12-08) |
| 29. Index Card Stack tab/`ContentSheet` physics (`+16 DIP` GPU `SpriteVisual` tail behind opaque `PageHost`, strict `ZIndex` layering, zero corner-pocket gap, strict `ΔX = 0 px`, 6x visual verification) (`v0.2.3-alpha.1`) | ✅ Done (2026-12-08) |
| 30. Permanent `LeftActivityRail` (`48 DIP`) + `WorkspaceTreePane`, 2-tier floating card stack (`0` white corner pixels under covers), readable tonal plates + `1 DIP` rim, off-by-default `1×1 px` micro-grain, `SkaldaMotion` GPU animations & `SettingsCard` Settings overhaul (`v0.3.0-alpha.1` Part 1/2) | ✅ Done (2026-12-17) |
| 31. Editor `+` fix & full UI button audit (`EveryButtonActionAuditTests`), lossless Notion `CF_HTML`+`PlainText` paste (`ClipboardPasteParser`), Android-parity 2-click P2P UX (`ShareInvite`, `dev`/`titles` mDNS, VPN hint, port `47820`), 12-language i18n & release **`v0.3.0-alpha.1`** (Part 2/2) | ✅ Done (2026-12-17) |
| 32. Full Windows client stabilization (SQLite profile-switch race fix, Win32 monitor geometry restore, `SystemThemeService` `theme=system` + Dark Mica Settings/shadow fix, 4-corner `10 DIP` `ContentSheet` clipping, deterministic `PagesTree` & `SkaldaMotion` animations, 5-frame visual audit) & promotion to **Public Beta (`v0.4.0-beta.1`)** | ✅ Done (2026-12-17) |
| 33. Cross-platform Windows ↔ Android P2P stabilization (bilateral `ShareInvite` + `MainWindow` floating card, real-time SHA-256 photo-cover/asset chunk sync, `5 s / 13 s` WebSocket heartbeat + VPN auto-reconnect + mDNS Ed25519 wakeup, live block presence contour + author/device badge) & release **`v0.4.0-beta.2`** | ✅ Done (2026-12-23) |
| 34. Stage 1 Windows UI/UX polish, Android `v0.2.5-pre-alpha.1` P2P/CRDT parity sync & live visual audit (pre-QA, no release) | ✅ Done (2026-12-24) |
| 35. Full QA audit remediation (all 42 Windows P0/P1/P2 findings closed: P2P security/CRDT/chunk auth, `Motion.HoverReveal` crash fix, import path-traversal hardening, WCAG AA Accent/Link contrast, tab/cover/DB/Zen UI polish, 12-lang i18n, live visual verification + 0 Event Viewer crashes) & release **`v0.4.0-beta.3`** | ✅ Done (2026-12-24) |
| 36. Live P2P lab bug-fix pass (`P2P-02`..`P2P-09`: Disconnect+Reconnect CRDT `ForgetSection`, `DispatcherQueueSaveScheduler` + live `Editor_PendingChanged` typing sync, RFC 6066 TLS SNI `skalda.p2p.local`, explicit `ShareInvite` decline + `ApprovedPeers` revocation, `(PeerId, SectionPageId)` Presence isolation, stale access modal guard, self-handshake block, P2P dialog/badge/tab-cover UI fixes) & release **`v0.4.0-beta.4`** | ✅ Done (2026-12-24) |
| 37. **Concept A ("Warm Tactile Paper & Index Stack")** permanent design code (`docs/design/design-tokens.json`, `DESIGN_SYSTEM.md`), production WinUI 3 rollout (6-level Light/Dark + Matte ladders, 8 OKLCH accents + custom seed + dynamic harmony, 12-paper palette with hue-inherited cards/code wells, 4 visual invariants verified on live `Skalda.exe`) & release **`v0.4.0-beta.5`** | ✅ Done (2026-12-25) |
| 38. **New `K2B` (`V6`) App Icon & 6 Selectable Color Skins** (9-frame shaped Win11 `.ico` pack + SVGs/PNGs/mono + `Skalda.Setup`, `AppIconTheme` persistence, live `AppWindow.SetIcon` + `.lnk` sync, 3×2 Settings picker & live About vector mark, 12-language i18n, live visual audit) & release **`v0.4.0-beta.6`** | ✅ Done (2026-12-25) |
| 39. **Critical P2P & Left Rail Stabilization, 30 Concept A Covers, Unified Network Panel & Anti-Slop QA Gate** (Win10/Win11 `LeftActivityRail` click fix + pure-GPU clipped sidebar collapse + Win10 Concept A matte surfaces; P2P 1st/2nd/N-th title sync + live `"__title__"` Presence with WCAG AA `>= 4.8:1` badges + multi-NIC/VPN LAN prioritization & parallel fallback + `[P2P]` structured logging + `<= 2.5 s` non-blocking AD detection; 30 curated Concept A covers in 4 categories + Getting Started `cover:fjord-mist`; unified «Рядом и сеть» panel + Concept A `RemotePageBanner`/`IncomingInviteCard`/toast/dialog audit; 12-language i18n; `GEMINI.md` Anti-Slop QA Gate; Core 874, ViewModels 290, Setup 23, live UI regression 29 passed; local commit only, no GitHub release) | ✅ Done (2026-12-25) |
| 40. **Adversarial Bug Hunt Remediation — Wave 1 (All 7 P0 + 6 Critical P1)** (`WIN-BUG-01` RFC 6066 SNI `"skalda.p2p.local"` + logged legacy `"Skalda-P2P"` inbound transition & rejection logs; `WIN-BUG-02` P2P watchdog tracking oldest in-flight RPC age so >45 s idle + RPC succeeds while blackholes still abort; `WIN-BUG-03` `RegexMatchTimeoutException`/`fromTimestamp` safe `ErrorValue` in formula engine; `WIN-BUG-04` full `"ink"`/`"sketch"` block support + reactive Concept A PNG preview & 12-lang placeholder; `WIN-BUG-05` guarded `async void` + `GetDeferral()` + post-`await` lifecycle checks across WinUI; `WIN-BUG-06` inbound CRDT/Fork JSON validation + `Block.Props` hardening; `WIN-BUG-07` corrupt `settings.json`/`vault.json`/`skalda.db` recovery without startup crash; `WIN-BUG-10` immediate Presence clear on `LostFocus` for blocks and `"__title__"`; `WIN-BUG-11` live Guest sidebar & Host `SharePolicy.SectionTitle` sync + `HasPendingTitleEdit` revert fix; `WIN-BUG-12` locale-aware decimal/percent parsing across `CellEditor` and `DatabaseService`; `WIN-BUG-13` `cover:*` round-trip in `MarkdownImportService`; `WIN-BUG-15` Guest relayed Presence TTL expiry + peer-leave relay; `WIN-BUG-16` SHA-256 self-healing/0-byte chunk sync, `CandidateHosts` preservation on decline/reconnect, Kahn leaf-first FK-safe subtree delete; Release build 0 errors/0 warnings; Core 887/887, ViewModels 296/296, Setup 23/23, 3× consecutive P2P runs 36+10 passed with 0 flakes; local commit only, no GitHub release) | ✅ Done (2026-12-25) |
| 41. **Adversarial Bug Hunt Remediation — Wave 2 (Remaining 7 P1 + All 4 P2, All 24/24 Closed)** (`WIN-BUG-08` upward-flipping viewport-clamped Slash/`@` popup without stealing editor focus; `WIN-BUG-09` direct `PathIcon`/`ContentPresenter` WCAG AA contrast refresh on `PageActionsPlate` across all 30 covers including `cotton-linen` Dark; `WIN-BUG-14` live 8 Concept A OKLCH accents + custom HEX `AdaptCustomAccent` picker in Settings + `HarmonizePageAccent` on `QuoteBar` & `TodoBox`; `WIN-BUG-17` 6 WinUI lifecycle/UI fixes across `BlockView`, `TabTail`/`ConditionalWeakTable`, `Toolbar`, `ShareDialog`, `PageTabViewModel.IsEmptyPage`, and `SettingsView`; `WIN-BUG-18` `CalcText` aggregation-aware formatting, `FilterMenu` guards, `BuildCalendar` clamping & inverted range support, unclipped 4-lane Kanban Board; `WIN-BUG-19` `Skalda.Setup` UAC firewall delegation & honest status, `ms-appx://`-safe `TryRemoveRules`, PowerShell env-var deferred self-delete; `WIN-BUG-20` dynamic `DisplayFormat.NumberFormats` & 12-lang localization of DB groups, views, rollup errors, and import warnings; `WIN-BUG-21`–`24` `Timer`/`LoopCts`/`TcpClient`/`JsonDocument` leak fixes, symmetric `ListValue` filters, cached per-section chunk auth, single-step tab wheel scroll, `BlockView.Code` `DialogService`, Bottom-Right `IncomingInviteCard` docking at `900×640` with zero `RemotePageBanner` overlap, `116 DIP` readable tabs, aligned DB active-view underline, non-VPN virtual adapter classifier, deterministic FNV-1a `pattern:*` hash, duplicate `spec.Order` + deleted-option group resilience, `SetupForm` polish, and `settings.notAvailable` cleanup; Release build 0 errors/0 warnings; Core 897/897, ViewModels 301/301, Setup 26/26, live UIA 39/39 + visual screenshot audit + 0 Event Viewer crashes; `BUG_HUNT_REPORT.md` removed; local commit only, no GitHub release) | ✅ Done (2026-12-25) |
| 42. **Stage 1 Windows Stabilization: Overlay Sticking Fix, Unified Concept A Theming, Legacy Gradient Removal, Firewall UAC + Toast & UI Cleanup** (`Motion.Overlay` deterministic generation guard + failsafe collapse timer + `CenterPoint` outside `ScopedBatch` + immediate `Normal`-priority `LeftActivityRail` passthrough restoration + mutual overlay exclusion; retired legacy Zen Gradient UI & neutralized legacy `gradient.enabled` on load; unified Concept A `App.xaml` / `ThemeResolver` / `ApplyDialogConceptA` / `RefreshAccentInSubtree` across Light/Dark themes, all 8 accents, `ShareDialog` neutral Close button, `DatabaseView`, `BlockView`, `SettingsView`, `AccountsPanel`, and `DialogService`; headless early-constructor `--configure-firewall --port <p> --exe "<path>"` UAC elevation with Win32 1223 cancellation handling, 7 s auto-hiding firewall toast & persisted `firewallPromptDismissed` across 12 languages; removed useless gear button in `ShareDialog`, replaced expanded `LanguageList` with compact `LanguageCombo`, unclipped Storage & P2P Settings buttons; Release build 0 errors/0 warnings; Core 897/897, ViewModels 306/306, Setup 26/26, live UIA 18/18 including 3-cycle real-click Settings/Search + 7-screenshot visual audit + 0 Event Viewer crashes; local commit only, no GitHub release) | ✅ Done (2026-12-26) |
| 43. **Stage 2 Concept A Visual Craft Polish: Tab Concave Fillets, Collapsed Page Emoji Rail, Clean Page Tree, Smooth DB View Switching & Wide-Screen Polish** (removed false folder-group card highlight in `PagesTree`, added quiet 1 px vertical nesting guide line + tactile active-only row pill with 3 px left accent bar + idempotent `VaultLauncher.SeedWelcome`; built `CollapsedPagesRail` vertical emoji/vector tile rail inside `LeftActivityRail` with `140–155 ms` pure GPU Composition transition, active indicator, instant tooltips, scroll, and `+` new-page button; restored seamless vector `9 DIP` concave base fillets (`ActiveTabFilletsHost`) matching active sheet/cover with `ΔX = 0 px` flush `Tab 0` and widened adaptive tabs up to `260 DIP`; eliminated DB view-switch layout collapse/flicker via persistent slots + `100 ms` `Motion.FadeSwitch` + `110 ms` `Motion.SlideFastX` indicator and enforced `PlacementMode.Bottom*` on DB `+` and toolbar flyouts; upgraded all 30 Concept A covers to crisp `2560×440` with micro-grain, layered ridges/rim highlights, and spacious 4-column `CoverPicker`; converted `PageActionsPlate` to a strictly horizontal top-right capsule; added tactile Concept A cards to Toggle/Callout blocks, calibrated `MaxTextWidth` to `800–820 DIP`, widened `/` slash menu to `340 DIP`, and polished uniform `172 DIP` Template Gallery cards; Release build 0 errors/0 warnings; Core 897/897, ViewModels 308/308, Setup 26/26, live UIA 66/66 passed + 20-screenshot visual audit across `1280×720` & `2560×1080` Light/Dark + 0 Event Viewer crashes) | ✅ Done (2026-12-26) |
| 44. **Public Beta Release `v0.4.0-beta.8`** (version bump in `VERSION` & `Directory.Build.props`, clean `CHANGELOG.md` release notes for Stages 42–43 — unified Concept A theming without gradient conflicts, Settings/Search sticking & Firewall UAC fixes, tab concave fillets, collapsed page emoji rail, clean page tree, smooth DB view switching & upgraded `2560×440` covers; verified Release build 0 errors/0 warnings, unit tests, live Release smoke check + 0 Event Viewer crashes, GitHub release `v0.4.0-beta.8`) | ✅ Done (2026-12-26) |
| 45. **Public Beta `v0.4.0-beta.9`** — Three remediation waves for vault recovery, autosave, revision assets, editor reliability, peer sync, read-only access and installer recovery. Refined tabs, editor menus, database cards and dialog dismissal. | ✅ Done (2026-12-30) |

Release verification on 2026-12-30 passed all 1,479 tests (927 Core, 323 ViewModels, 33 Setup and 196 UI) with no skips. The Release build had zero warnings and errors. The Windows Application log recorded no Skalda crashes during the verification run. The UI harness retains the launched process handle to verify normal exit while Search, Trash or Settings is closing.

## Handoff and open items (2026-11-24, tag `v0.1.0-pre-alpha.1`)

All eight stages are done; **no task is half-finished**. At the release 592 tests were green (Debug build, the run
that preceded the release): Core 343, ViewModels 156, Setup 21, UI 72 (of which 36 are the layout audit matrix).
`dist/` is not committed: `scripts/release-milestone.ps1` rebuilds the app, the zip and the installer.

**Set up on another PC**
- Windows 10 1809+ or Windows 11, .NET SDK 10.0.404 (a `global.json` is not used, newer 10.x should do),
  Windows App SDK comes from NuGet (2.7.0). No other installs: the app is self-contained and unpackaged.
- `dotnet build Skalda.sln`, `dotnet test Skalda.sln`, `dotnet publish src/Skalda.UI.WinUI -c Release -o dist/Skalda`.
- UI tests drive the real app through UI Automation: run them on an unlocked desktop and leave the mouse and
  keyboard alone (`SKALDA_UI_TEST_DIST=1` runs them against `dist/Skalda`). They use temp vaults and temp settings
  folders and never touch `Documents\Skalda` or `%LOCALAPPDATA%\Skalda`.
- Opt-in probes: `SKALDA_PERF=1` (view-model `PerfProbe`, vault size with `SKALDA_PERF_BLOCKS/ROWS/PAGES`,
  keep the vault with `SKALDA_PERF_VAULT=<new folder>`), `SKALDA_PERF_VAULT=<folder> --filter PerfUiProbe`,
  `SKALDA_SCREENSHOTS=1` (screenshot probes, written to `%TEMP%\skalda-ui-screenshots`).
- Git author is set per repository; commits end with a `Co-Authored-By` line.

**Not done (ideas for a next round, none is blocking)**
- *Checks by hand:* drag-and-drop (tree, blocks, board cards, file drop); a screen reader (Narrator/NVDA);
  a few days of real use on a copy of a real Notion export.
- *Editor:* equations are shown as TeX source, not rendered; no mouse selection across several blocks (use
  Esc + Shift+Up/Down); "copy synced block" has no UI; cover reposition (`cover_offset`) has no UI.
- *Databases:* templates have no UI (Core supports them); nested filters can only be cleared; formulas are
  edited in a plain prompt; `current.prop("x")` on related pages is not supported; non-table views show only
  the title until properties are switched on.
- *Notion:* CSV import loses relation, rollup, formula and person types; Notion-hosted files in API JSON become
  bookmarks (offline app); Markdown export drops underline and writes toggles as bullets (use the Skalda backup).
- *Performance:* a database query still reads all rows (about 85 ms per 5,000); only the display is paged.
- *Release:* no code signing (SmartScreen may warn), no auto-update. The installer is a web bootstrapper: it needs the release
  page to be downloadable without signing in, so a **private** repository only works for people who download the zip in a
  browser and run `Skalda.Setup.exe --payload <zip>`. GitHub's `releases/latest/download/...` skips pre-releases.
- *Stage 8 gaps:* translations were written with AI assistance and are not reviewed by native speakers; the 8K/16K layouts are
  simulated (no physical 8K/16K display, no FPS measurement); accounts / LAN collaboration / reminders / AI assistant only store
  preferences; the portable-archive fallback of `release-milestone.ps1` for git/gh was written but not exercised (both were installed);
  raw system exception texts and undo labels are not translated.
- *Release script:* needs the GitHub sign-in in a browser (`gh auth login --web`); it reuses an existing `gh` or Git Credential Manager session first.

**Repository:** public GitHub repository `SayoMind/skalda` (https://github.com/SayoMind/skalda), branch `main`. Git pushes on this PC use the GitHub CLI as credential helper (set in the repository's local git config only).

## Stage 38 — New `K2B` (`V6`) App Icon, 6 Selectable Color Skins & Release `v0.4.0-beta.6` ✅ (2026-12-25)

1. **Production `K2B` (`V6`) Icon Pack (`tools/make-icon.ps1`, `src/Skalda.UI.WinUI/Assets/`, `assets/branding/`, `src/Skalda.Setup/skalda-icon-64.png`):**
   - Generated 9-frame (`16, 20, 24, 32, 40, 48, 64, 128, 256 px`) transparent-background shaped Win11 `.ico` files for all 6 Concept A color skins (`skalda-icon-paper.ico`, `walnut`, `cranberry`, `ochre`, `moss`, `slate`), updated default `Skalda.ico` and `Skalda.Setup` (`ApplicationIcon` + `skalda-icon-64.png`), and regenerated branding SVGs/PNGs including the monochrome mark (`skalda-mark-mono.svg`).
2. **Core Registry, Settings Persistence & Live Windows 11 Switching (`AppIconThemes.cs`, `AppSettings.cs`, `MainViewModel.cs`, `SettingsViewModel.Theming.cs`, `AppIconService.cs`, `MainWindow.xaml.cs`):**
   - Added `AppIconThemes` registry (`Normalize` safe fallback to `paper`), persisted `AppearanceSettings.AppIconTheme`, wired live `AppWindow.SetIcon` on startup and on every switch (taskbar + `Alt+Tab` without restart), and added best-effort background Desktop / Start Menu `Skalda.lnk` `IShellLinkW` icon refresh with `SHChangeNotify(SHCNE_ASSOCCHANGED)`.
3. **Settings UI, Live Vector Mark & 12-Language Localization (`SkaldaAppIconView.cs`, `SettingsView.xaml`, `SettingsView.xaml.cs`, `Strings/*.json`):**
   - Built pure-vector `SkaldaAppIconView` (`V6` / `K2B`) used in the new 3×2 **App icon color** `SettingsCard` (concentric `6 DIP` tiles inside `10 DIP` card, WCAG AA adaptive contrast in Light/Dark/Zen modes, calm taskbar pinning hint) and the live reactive About emblem.
   - Localized all 9 new keys (`app.iconColor`, `app.iconColorDesc`, `app.iconColorHint`, `app.icon.*`) across all 12 supported languages.
4. **Verification Gate:**
   - Release build (`dotnet build Skalda.sln -c Release --disable-build-servers`): **0 errors, 0 warnings**.
   - Tests: `Skalda.Core.Tests` (**861/861**, including `AppIconThemesTests` ICO header/9-frame validation & `LocalizationCompletenessTests`), `Skalda.ViewModels.Tests` (**286/286**, including `ThemingSettingsTests`, `UiHygieneTests`, `LocalizationCoverageTests`, `EveryButtonActionAuditTests`), `Skalda.Setup.Tests` (**23/23**), and live `Skalda.UI.Tests` (**12/12** across `SettingsFlowTests`, `AppearanceFlowTests` including `App_icon_color_tiles_switch_and_persist_in_settings`, and `AccessibilityTests`).
   - Visually verified 5 live Release `Skalda.exe` screenshots (Dark/Light Appearance 3×2 picker + About live Cranberry & Pine Moss emblems), removed `.verify-shots/`, and confirmed **0** Event Viewer errors.

## Stage 37 — Concept A ("Warm Tactile Paper & Index Stack") Design Code, WinUI 3 Rollout & Release `v0.4.0-beta.5` ✅ (2026-12-25)

1. **Permanent Cross-Platform Design Code (`docs/design/design-tokens.json`, `DESIGN_SYSTEM.md`):**
   - Added machine-readable token contract `docs/design/design-tokens.json` covering the 6-level Light/Dark + Matte (`DisableTransparency`) surface ladders, 8 calibrated autumn/forest OKLCH accents + custom seed formula (`>= 4.5:1` WCAG AA), 12-paper color matrix (default cotton/walnut + 11 colored papers with hue-inherited `InactiveTabHover`, `ElevatedCard`, `CodeWell`, and `BorderTint` plus dynamic accent harmony), P2P semantic statuses, 6-color Presence palette, callouts, markers, DB tags, code syntax, platform geometry (Windows / Android Tablet / Android Phone), concentric radius formula `R_inner = max(4, R_outer - padding)`, index-card overlap/contact shadows, typography, and motion curves.
   - Updated `DESIGN_SYSTEM.md` to reference `docs/design/design-tokens.json` and codify all 4 strict visual invariants.
2. **Core Theming & P2P Palette (`ConceptATokens.cs`, `CoverGeometry.cs`, `Wcag.cs`, `PageColors.cs`, `AdaptiveContrastEngine.cs`, `ThemeSpec.cs`, `P2PCoordinator.cs`):**
   - Implemented `ConceptATokens` (surface ladders, 8 OKLCH accents with Cranberry default, `AdaptCustomAccent`, P2P semantics, 6-color Presence palette, warm DB tags), `CoverGeometry.ConcentricInnerRadius`, `AdaptiveContrastEngine.HarmonizePageAccent` (`135°..225°` chroma dampening & `<= 32°` lightness separation), and extended `PagePalette` across all 11 colored papers + default paper.
3. **WinUI 3 Production Rollout & 4 Visual Invariants (`App.xaml`, `ThemeResolver.cs`, `ShellGrid.cs`, `Toolbar.cs`, `MainWindow.Appearance.cs`, `MainWindow.Surface.cs`, `MainWindow.xaml`, `PageView.xaml.cs`, `BlockView.xaml/.cs`, `PageEditorView.xaml`, `DbUi.cs`, `PageColorPicker.cs`, `SettingsView.xaml`):**
   - Rolled out warm cotton Light (`#E9E2D7` → `#F1EBE1` → `#FAF7F1`, `#241E1A` ink) and anti-halation Dark (`#14110F` → `#1D1815` → `#25201C`, `#EDE6DC` ink), clean Matte `DisableTransparency` plates, calibrated warm Mica tint (`0.78/0.86` tint, `0.88/0.95` luminosity), and full WinUI `SystemAccentColor*` + control brush overrides (`CheckBox`, `ToggleSwitch`, `Slider`, `ListView` selection pill, `QuoteBar`, `AccentButtonStyle`) to Concept A Cranberry.
   - Verified all 4 visual invariants on live Release `Skalda.exe` (3 visual audit passes with 2× macro crops, zero Event Viewer crashes): flush `Tab 0` corner (`ΔX = 0 px`), monolithic active coverless spine with zero horizontal seam, strictly isolated single-tab hover (`×` pill glows only over `×`), and concentric `6 DIP` inner corners inside `10 DIP` shell capsules, menus, and cards.
4. **Verification Gate:**
   - `dotnet build Skalda.sln -c Release --disable-build-servers`: **0 errors, 0 warnings**.
   - Tests: `Skalda.Core.Tests` (**849/849**), `Skalda.ViewModels.Tests` (**285/285**), `Skalda.Setup.Tests` (**23/23**), and live pixel-regression `Skalda.UI.Tests` (**20/20** across `WorkspaceCornerAndTabFlushUiTests`, `TabCoverRenderingUiTests`, `ThemeContrastUiTests`, `BetaStabilizationUiTests`).

## Stage 36 — Live P2P Lab Remediation & Release `v0.4.0-beta.4` ✅ (2026-12-24)

1. **Core P2P, CRDT & TLS Fixes (`CrdtDocumentEngine.cs`, `CrdtWorkspaceBridge.cs`, `P2PTransport.cs`, `P2PProtocol.cs`, `P2PModels.cs`, `P2PCoordinator.cs`):**
   - **P2P-02:** Added `CrdtDocumentEngine.ForgetSection(sectionPageId)` and invoked it on `DisconnectFromSectionAsync`, `KickRevoke`, and `CrdtWorkspaceBridge.OnSectionDisconnected` (clearing `_seenOps`, `_opLog`, `_blocks`, `_pageMeta`, DB/comment caches, and guarding fast reconnects) so reconnecting to a previously disconnected section restores every body block.
   - **P2P-04 & P2P-08:** Standardized TLS SNI and ephemeral X.509 CN + SAN DNS to RFC 6066 multi-label FQDN `"skalda.p2p.local"` (`P2PTransportHost.TlsSniHost`), exposed `NegotiatedSni`, and rejected self-handshakes, self-invites, and mismatched peer Ed25519 fingerprints on both client and server.
   - **P2P-05:** Extended `ShareInviteAckPayload` with optional `Accepted`/`Status`/`SectionPageId`, added `DeclineShareInviteAsync` + `ShareInviteDeclinedEvent`, revoking the declining peer's Ed25519 fingerprint from `ApprovedPeers` and notifying `ShareDialog` immediately with localized `p2p.inviteDeclined` across all 12 languages.
   - **P2P-06:** Keyed `_presenceByPeer` and `RemovePeerPresenceIfNoLiveSession` by `(PeerId, SectionPageId)` so disconnecting one of two concurrent sessions with the same peer clears Presence strictly on the closed section.
2. **ViewModel & WinUI 3 Fixes (`DispatcherQueueSaveScheduler.cs`, `SyncContextSaveScheduler.cs`, `App.xaml.cs`, `MainViewModel.cs`, `PageEditorView.xaml.cs`, `P2PViewModel.cs`, `ShareDialog.cs`, `MainWindow.xaml.cs`, `BlockView.xaml*`, `MainWindow.TabCover.cs`, `Strings/*.json`):**
   - **P2P-03:** Added `DispatcherQueueSaveScheduler` + `DispatchSaveScheduler` and passed explicit `DispatcherQueue` scheduling/dispatching from `App.OnLaunched` so `AutoSaveCoordinator` never degrades to `ManualSaveScheduler` when `SynchronizationContext.Current == null`; wired `PageEditorView.Editor_PendingChanged` to a `250 ms` P2P (`350 ms` local) debounce timer so live typing commits and syncs without `LostFocus`.
   - **P2P-07:** Re-verified `IsPendingRequestActive(req.RequestId)` before, inside, and after `DialogService.RunExclusiveAsync` in `MainWindow.xaml.cs`, eliminating queued stale access dialogs after resolving requests inside `ShareDialog`.
   - **P2P-09:** Fixed Russian button clipping in `ShareDialog` InfoBar, `ShareDialogNearbyButton`, and incoming request `ContentDialog`; moved `BlockView`'s `PresenceAuthorBadge` to dedicated top `Row 0` above block text (`Row 1`) with updated `IsInOwnRow` bounds; made `MainWindow.TabCover` defer photo-cover text color switch until `BitmapImage.ImageOpened` fires atomically.
3. **Verification:**
   - Release build (`dotnet build Skalda.sln -c Release --disable-build-servers`): **0 errors, 0 warnings**.
   - Unit tests: `Skalda.Core.Tests` **848/848**, `Skalda.ViewModels.Tests` **285/285**, `Skalda.Setup.Tests` **23/23** (0 failures).
   - P2P E2E + Parity + ViewModel P2P regression suite: **19/19 Core + 7/7 ViewModels × 3 consecutive runs** (0 flakes).
   - `Skalda.UI.Tests` (`P2PUiTests` + `TabCoverRenderingUiTests`): **4/4 passed**.
   - Live Release `Skalda.exe` (`--language ru-RU`) visual inspection of main editor, `RailP2PFlyout`, and authenticated `ShareDialog`: all buttons unclipped, **0 Event Viewer crashes**.

## Stage 35 — Full QA Audit Remediation, Live Visual Verification & Release `v0.4.0-beta.3` ✅ (2026-12-24)

1. **P2P Security, Subtree Scope, Chunk Limits & CRDT Convergence (`P2PCoordinator.cs`, `MdnsPeerDiscovery.cs`, `P2PTransport.cs`, `P2PChunkSyncService.cs`, `CrdtDocumentEngine.cs`, `CrdtWorkspaceBridge.cs`, `P2PForkService.cs`, `Comments.cs`):**
   - Removed `dom=` Active Directory domain broadcast from LAN mDNS TXT announcements and enforced fail-closed `DomainAttestationVerifier` for `ShareAdmissionMode.AdDomainOrGroup` auto-admission.
   - Enforced strict subtree, `IncludeSubpages=false`, `LocalIsPrivatePageOrBlock`, `LocalBlockPageResolver`, and authenticated remote author checks across incoming `CrdtOperations` and `CrdtSnapshotResponse`.
   - Gated `ChunkManifestRequest`/`ChunkDataRequest` strictly to asset hashes referenced by the session's shared section (`IsAssetAuthorizedForSession`), capped incoming chunked assets at `128 MiB` / `4096` chunks with cumulative byte verification, and sanitized extensions on both send and receive.
   - Added independent LWW clocks (`InsertClock`, `MoveClock`, `TypeClock`) in `CrdtDocumentEngine`, atomic `lock (_gate)` op creation, per-connection FIFO inbound/outbound channels, relayed guest presence identity preservation, strict `IsSectionSharedOrRemote` presence broadcast scoping, transactional `CommitForkToWorkspace`, topological section-tree import, and socket/stream cleanup on rejected handshakes and teardown.
2. **Import/Storage Hardening, Installer SHA-256 & UTF-8 Release Script (`NotionImporter.cs`, `MarkdownImportService.cs`, `DatabaseTransferService.cs`, `AssetStore.cs`, `SmbNetworkStorageProvider.cs`, `Vault.cs`, `ExportPlan.cs`, `MarkdownExportService.cs`, `ZipLimits.cs`, `InstallerEngine.cs`, `scripts/release-milestone.ps1`):**
   - Blocked rooted/UNC/`..` path traversal outside import roots and hardened ZIP extractors against `\` directory entries and overflow.
   - Synchronized `AssetStore` operations under `Vault.SyncRoot`, serialized SMB sync under `_asyncSyncGate` with streaming SHA-256 and path containment checks, used atomic `.tmp` ZIP writes, and required non-empty SHA-256 verification for remote HTTP(S) downloads in `Skalda.Setup`.
   - Fixed UTF-8 no-BOM handling for `CHANGELOG.md` and `dist/release-notes.md` in `release-milestone.ps1`, propagated `-p:Version`, isolated `-NoPublish`, and verified PortableGit exit codes; removed all test/placeholder corporate domain strings across code and tests.
3. **WinUI 3 Crash, Teardown, Dialog Gate, WCAG AA Contrast & Visual Polish (`Motion.cs`, `Toolbar.cs`, `RichTextBridge.cs`, `PageColorPicker.cs`, `CoverPicker.cs`, `MainWindow.*.cs`, `PageView.xaml*`, `DialogService.cs`, `BlockView.xaml.cs`, `DatabaseView.cs`, `SettingsCard.cs`, `SettingsView.xaml.cs`, `ShareDialog.cs`, `Strings/*.json`):**
   - Fixed native WinUI Composition crash (`0xc000027b` / `Context: Translation`) in `Motion.HoverReveal` when animations are enabled; migrated `Motion` static element maps to `ConditionalWeakTable` with guaranteed `ShrinkOut` completion callbacks.
   - Ordered P2P stop/dispose before `Workspace.Dispose()`, deferred tab eviction check during drag-reorder, unified per-`XamlRoot` `ContentDialog` serialization via `DialogService`, detached timers/events on `Unloaded`, and reset scroll/hover state + auto-dismissed flyouts on tab switch.
   - Fixed `Toolbar.Accent` / `AccentButtonStyle` contrast to compute WCAG AA ink via `AdaptiveContrastEngine` against the actual rendered OS accent color (e.g., pure white on dark teal `#3D7575`), adapted `RichTextBridge` links to WCAG AA, removed the `#000000` shadow artifact behind `+` on scrolling tab strips, lowered compact tab title cutoff (`78 DIP`), fixed 0-byte/failed cover fallback, fixed narrow `DatabaseView` header clearance, fitted all 4 cover swatch rows + custom expander in `PageColorPicker`, replaced raw glyphs with crisp vector `PathIcon`s (`+` / `smile`), preserved Zen `SettingsCard` styling, normalized `csharp` → `c#`, reflected `--language` overrides, stabilized `ShareDialog` IP input during mDNS ticks, and completed 12-language localization.
4. **Verification & Live Visual Check:**
   - Release build (`dotnet build Skalda.sln -c Release --disable-build-servers`): **0 errors, 0 warnings**.
   - Unit tests: `Skalda.Core.Tests` **844/844**, `Skalda.ViewModels.Tests` **282/282**, `Skalda.Setup.Tests` **23/23** (0 failures).
   - `P2PRealNetworkE2ETests` + `CrossPlatformP2PParityTests`: **15/15 × 3 consecutive runs** (0 flakes).
   - Targeted `Skalda.UI.Tests`: **23/23 passed** (including `Audit_CoversEveryScreenOfTheApp`, narrow DB header, tab/corner flush, beta stabilization, tab covers, theme contrast, P2P UI).
   - Live Release `Skalda.exe` visual verification across all affected views (9-tab dark editor/comments, CoverPicker 4-row fit, 0-byte cover fallback, RailP2PFlyout dark teal Accent button, 900px scrolling tab strip, 480px narrow database, DB row `+` icon, Zen Settings General `--language en-US` & Storage cards): all verified visually clean, **0 Event Viewer crashes**.
   - Updated `GEMINI.md` with mandatory pre-build `Skalda.exe` stop and pre-release live screenshot/Event Viewer verification rules.

## Stage 34 — Windows UI/UX Polish, Android P2P/CRDT Parity Sync & Live Visual Audit (Pre-QA) ✅ (2026-12-24)

1. **Android `v0.2.5-pre-alpha.1` P2P & CRDT Security/Convergence Parity (`P2PCoordinator.cs`, `CrdtDocumentEngine.cs`, `CrdtWorkspaceBridge.cs`, `P2PForkService.cs`, `P2PModels.cs`, `P2PTransport.cs`, `P2PChunkSyncService.cs`, `MainViewModel.cs`, `P2PViewModel.cs`, `ShareDialog.cs`):**
   - Enforced strict session and section-subtree authorization across `CrdtOperations`, `CrdtSnapshotRequest`, `SectionForkRequest`, `ChunkManifestRequest`, and `ChunkDataRequest`, plus non-blank TLS certificate thumbprint validation.
   - Added LWW clock register for `PageMetaUpdate` in `CrdtDocumentEngine` and converged-state SQLite materialization in `CrdtWorkspaceBridge` (`BlockInsert`, `BlockDelete`, `BlockMove`, `BlockTypeChange`, `PageMetaUpdate`, `DatabaseCellSet`) so stale inserts never resurrect deleted blocks and concurrent metadata edits converge deterministically; tracked local block moves (`_knownPosition`).
   - Wired `SharePolicy.IncludeSubpages` end-to-end across `ShareDialog` (*Only this page* / *Entire branch*), `P2PViewModel` (preserving `ApprovedPeers`), `P2PForkService.BuildSectionTree`, `CrdtWorkspaceBridge.SeedSectionSnapshot`, and `P2PCoordinator`.
   - Fixed post-connect presence race in `P2PCoordinator` (preserving latest local block focus instead of overwriting with `null`), added `ReconnectTarget` `_wakePending` latch, connection teardown cleanup on failed `AccessRequest`, `PendingRequests` pruning, multi-session-safe `RemovePeerPresenceIfNoLiveSession`, and extension preservation in `P2PChunkSyncService`.
   - Added 3 regression tests in `CrossPlatformP2PParityTests`.
2. **WinUI 3 & Index Card Stack UI/UX Polish (`PageView.xaml.cs`, `MainWindow.Surface.cs`, `PageEditorView.xaml`, `PageEditorView.xaml.cs`, `CoverPicker.cs`, `EmojiPicker.cs`, `DatabaseView.cs`, `CollaborationViews.cs`):**
   - Fixed hover-revealed `PageActionsPlate` overlapping full-page `DatabaseView` toolbar (`Create` / `…`) and `RemotePageBanner` when no cover is set (caught in live screenshot `02_dark_database.png`) by applying right clearance to `DatabaseHost` and `RemotePageBanner` and subscribing to `ContentStack.SizeChanged`.
   - Refreshed inactive tab overlap shadows inside `UpdateTabGeometry()`, routed photo/pattern cover header Presence avatar contrast through `ComputeCoverBackingColor`, upgraded `/` slash menu `PickerBorder` to `ShellCornerRadius = 10 DIP` + `SkaldaPopupBackground` + dynamic theme sync + narrow-window horizontal clamping, added active swatch selection badges to `CoverPicker`, synced `EmojiPicker` skin-tone & `CommentCards` reaction flyout themes, localized `DatabaseView` Layout submenu items (`L.T("db.view." + type)`), and updated `DatabaseView`, `CommentsPanel`, and `HistoryPanel` to rebuild on `ActualThemeChanged` with `AdaptiveContrastEngine` diff/error colors.
3. **Verification:** Release build (`dotnet build Skalda.sln -c Release --disable-build-servers`, `0` errors, `0` warnings), `Skalda.Core.Tests` **836/836**, `Skalda.ViewModels.Tests` **278/278**, `Skalda.Setup.Tests` **22/22**, 3x flake-free `P2PRealNetworkE2ETests` + `CrossPlatformP2PParityTests` (**15/15 × 3**), visual inspection of 8 live `Skalda.exe` screenshots across Dark Mica, Light, Zen Gradient, Solid (`DisableTransparency`), Settings, Database, narrow, and 21:9 ultrawide layouts (followed by `.verify-shots/` removal), `0` Event Viewer crashes, and `0` forbidden strings.

## Stage 33 — Cross-Platform Windows ↔ Android P2P Stabilization & Release `v0.4.0-beta.2` ✅ (2026-12-23)

1. **Bilateral Windows ↔ Android Invitations (`P2PTransport.cs`, `MdnsPeerDiscovery.cs`, `P2PCoordinator.cs`, `P2PViewModel.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`):**
   - Fixed Windows → Android `ShareInvite` delivery over port `47820`: `TargetHost = "Skalda-P2P"` TLS SNI, SHA-1 cert thumbprint binding, case-insensitive 16/64-char Ed25519 fingerprint matching, bounded `750 ms` `CloseOutputAsync` teardown (compatible with Android's immediate `RawWebSocketFraming` close), multi-NIC `224.0.0.251` mDNS multicast group join, and localized human-readable LAN/VPN/firewall diagnostics across all 12 languages.
   - Auto-started P2P host + mDNS in `MainWindow` when authenticated and wired `IncomingInviteCard` on the UI thread (`<Author> (<Device>) shares page "<Title>"` with **Accept** / **Decline** buttons) that connects and opens the shared page tab automatically upon accept.
2. **Real-Time SHA-256 Photo-Cover & Media-Asset Sync (`AssetChunking.cs`, `P2PChunkSyncService.cs`, `CrdtWorkspaceBridge.cs`, `P2PCoordinator.cs`, `MainViewModel.cs`):**
   - Added bidirectional `AssetChunkManifest` JSON compatibility (`chunkHashes` array from Android 64 KB chunks ↔ `chunks` array on Windows 256 KB chunks) and thread-dispatched `AssetStore` reads/imports.
   - Automatically fetches missing `asset:<sha256>` covers, icons, and block media chunks in both directions (Guest ← Host and Host ← Guest), verifies per-chunk and full-file SHA-256, and fires reactive `Workspace.NotifyExternalChange` so open `PageView` covers and tab spines update live without reloading.
3. **WebSocket Ping/Pong Heartbeat, VPN Drop Recovery & Auto-Reconnect (`P2PTransport.cs`, `P2PCoordinator.cs`, `MdnsPeerDiscovery.cs`, `RailP2PFlyout.cs`, `PageView.xaml`, `Bind.cs`):**
   - Configured RFC 6455 `WebSocketCreationOptions` (`KeepAliveInterval = 5 s`, `KeepAliveTimeout = 13 s`) plus watchdog `ForceAbort()`, immediately closing dead sockets on silent VPN/network drops, clearing stale peer presence, and transitioning remote status in `RemoteSectionsPanel` and `RemotePageBanner` to `Reconnecting…` (`Переподключение…`) and `Offline`.
   - Added background exponential reconnect (`2 s → 4 s → 8 s`), instant wakeup on mDNS `PeerAnnounced` with matching Ed25519 `KeyFingerprint` (even when IP/port changed), and automatic post-reconnect `CrdtSnapshotRequest` + delta push.
4. **Live Block Presence Contour & Author/Device Badge (`BlockView.xaml`, `BlockViewModel.cs`, `PageEditorViewModel.cs`, `PageView.xaml`, `PageView.xaml.cs`, `P2PCoordinator.cs`):**
   - Added colored `1.5 DIP` block contour + `3.5 DIP` left stripe (`Bind.HexAlphaBrush`) and WCAG AA (`>= 4.5:1` via `AdaptiveContrastEngine`) pill badge (`Author · Device`), live `PageTopBar` participant avatars, typing presence keepalive, and automatic `15 s` inactivity + disconnect cleanup.
   - Fixed `[ThreadStatic]` echo-suppression and unified `Vault.SyncRoot` SQLite locking across `CrdtWorkspaceBridge`, `Vault`, `SqliteExtensions`, and `P2PChunkSyncService`.
5. **Verification:** Release build (`0` errors, `0` warnings), `Skalda.Core.Tests` **833/833**, `Skalda.ViewModels.Tests` **278/278**, `Skalda.Setup.Tests` **22/22**, and 3 consecutive flake-free runs of `P2PRealNetworkE2ETests` + `CrossPlatformP2PParityTests` (**12/12 × 3**).

## Stage 32 — Full Windows Client Stabilization & Promotion to Public Beta (`v0.4.0-beta.1`) ✅ (2026-12-17)

1. **Profile-Switch SQLite Race & Unpackaged Window Geometry Restore (`Vault.cs`, `Workspace.cs`, `AutoSaveCoordinator.cs`, `PageEditorViewModel.cs`, `PageTabViewModel.cs`, `MainViewModel.cs`, `App.xaml.cs`, `MainWindow.xaml.cs`, `MonitorWorkAreaProvider.cs`):**
   - Added thread-safe `Vault.IsDisposed` / `IsOpen`, `AutoSaveCoordinator.Shutdown(reason)` + `IDisposable`, `PageEditorViewModel.Detach()`, and `MainViewModel.PrepareForCloseOrSwitch(reason)` invoked in `App.Reopen` and `MainWindow.Closed` *before* window teardown and `Vault.Dispose()`, eliminating `ExecuteReader can only be called when the connection is open` on delayed `LostFocus` / `FlushPending` (`ProfileSwitchAutoSaveRaceTests`).
   - Replaced WinRT `DisplayArea.FindAll()` (which threw `Требуемый класс отсутствует в ClassFactory` in unpackaged WinUI 3) with pure Win32 `EnumDisplayMonitors` + `GetMonitorInfoW` (`MonitorWorkAreaProvider`) + `WindowGeometry.FitInto` + `AppWindow.MoveAndResize`.
2. **`theme=system + backdrop=mica` Dark-OS Contrast & Pure-Black Floating Shadow (`SystemThemeService.cs`, `ThemeResolver.cs`, `MainWindow.xaml.cs`, `MainWindow.Appearance.cs`, `MainWindow.Surface.cs`, `SettingsView.xaml.cs`, `SettingsCard.cs`):**
   - Added `SystemThemeService` (`UISettings.GetColorValue(UIColorType.Background)` + live `ColorValuesChanged`) so `theme=system` always resolves to concrete `ElementTheme.Dark` / `ElementTheme.Light` across `RootGrid`, `SettingsOverlay`, `AdaptiveContrastEngine`, dialogs, and flyouts—fixing light-gray `SettingsCard`s under white text (`WCAG AA >= 4.5:1`).
   - Switched `ShadowReceiver` casters to `#FF000000` inset by `4.0–5.0 DIP` (`> 2.93 DIP` 10-DIP corner chord) with `#000000` `DropShadow`, removing the whitish shadow halo on Dark Mica.
3. **4-Corner `10 DIP` `ContentSheet` Clipping & Deterministic Tree Animations (`MainWindow.Surface.cs`, `PageView.xaml`, `PageView.xaml.cs`, `Bind.cs`, `MainWindow.xaml`, `MainWindow.Sidebar.cs`, `Motion.cs`, `Toolbar.cs`):**
   - Replaced full-height `PageHost.Background` cover painting with top-only `296 DIP` `CoverTopCornerBacking` and enforced 4-corner `10 DIP` Composition `RectangleClip` + `CornerRadius` across `PageHost`, `PageRoot`, `PageBody`, `CoverArea`, `PageBodySurfaceBacking`, `SheetSurface`, and `PaperClipHost` (`WorkspaceCornerAndTabFlushUiTests` **10/10**).
   - Removed `AddDeleteThemeTransition` from `PagesTree`'s virtualized `TreeViewList`, added deterministic `EnsureTreeContainerVisible` (`Motion.ResetToRest`) on `Loaded` / `ContainerContentChanging` / `Collapsed`, and added self-healing `150 ms` `Motion.TreeRowReveal` so child subpages never strand at `Opacity = 0` (`BetaStabilizationUiTests` **3/3**).
4. **Public Beta (`v0.4.0-beta.1`) Branding & Verification:**
   - Visually inspected all 5 `.verify-shots/` screenshots (`01_system_dark_mica_main`, `02_system_dark_mica_settings`, `03_sheet_all_4_corners_zoom6x`, `04_tree_expanded_after_toggle`, `05_light_theme_full`) and deleted `.verify-shots/`.
   - Updated `VERSION`, `Directory.Build.props`, `README.md`, `CHANGELOG.md`, `DESIGN_SYSTEM.md`, `scripts/release-milestone.ps1`, and `about.stage` / `about.license` across all 12 localization dictionaries.
   - Verified Release build (`0` errors, `0` warnings), `Skalda.Core.Tests` **828/828**, `Skalda.ViewModels.Tests` **277/277**, `Skalda.Setup.Tests` **22/22**, 3x consecutive `P2PRealNetworkE2ETests` + `CrossPlatformP2PParityTests` (**7/7 × 3**), and live `Skalda.UI.Tests` UIA suites **50/50**.

## Stage 31 — Editor `+` Fix, Full Button Audit, Lossless Notion Paste, Android-Parity 2-Click P2P UX & `v0.3.0-alpha.1` Release (Part 2/2) ✅ (2026-12-17)

1. **Editor `+` Button Fix & Total UI Button Audit (`BlockView.xaml`, `BlockView.xaml.cs`, `PageEditorView.xaml.cs`, `PageEditorViewModel.cs`, `Helpers/Motion.cs`, `EveryButtonActionAuditTests.cs`):**
   - Fixed `Motion.HoverReveal` unconditionally enabling `IsHitTestVisible` on decorative `HoverPlate` (added `isInteractive: false`), eliminated composition-only `Translation` hit-test offset on interactive `Gutter` and `PageActionsGrid`, preserved `Gutter` visibility while `PlusButton.IsPressed` / `Handle.IsPressed`, guarded `IsReadOnly`, and ordered `Focus(id, 1)` + `Slash` open/fill + `PickerPopup` anchoring on the newly inserted block (`Motion.ContentSwitch`).
   - Audited every `Button`, `ToggleButton`, `AppBarButton`, `MenuFlyoutItem`, `SplitButton`, and `HyperlinkButton` across all views and added `EveryButtonActionAuditTests` (live state-transition checks + static XAML button wiring audit).
2. **Lossless Notion Clipboard Paste (`ClipboardPasteParser.cs`, `PageEditorViewModel.cs`, `BlockView.xaml.cs`, `NotionClipboardPasteTests.cs`, `NotionPasteEditorTests.cs`):**
   - Implemented `ClipboardPasteParser` reading both `StandardDataFormats.Html` (`CF_HTML` with UTF-8 byte-offset fragment slicing & marker handling) and `StandardDataFormats.Text` (`CF_UNICODETEXT`), converting Notion headings, paragraphs, `<br>`, nested lists, checkboxes, quotes, code blocks, nested `<div>`s, and inline marks/links, with automatic cross-verified plain-text fallback and atomic single-transaction Undo/Redo.
3. **Android-Parity 2-Click P2P UX & Protocol (`P2PProtocol.cs`, `P2PModels.cs`, `P2PNetwork.cs`, `MdnsPeerDiscovery.cs`, `P2PCoordinator.cs`, `P2PViewModel.cs`, `ShareDialog.cs`, `RailP2PFlyout.cs`, `CrossPlatformP2PParityTests.cs`):**
   - Added `ShareInvite (60)` / `ShareInviteAck (61)` wire messages, `dev=` and `titles=` mDNS TXT records + immediate PTR query replies, automatic empty-`SectionPageId` resolution on host, unified port `47820`, live `NetworkChange` re-announcement, and VPN interface filtering + human VPN LAN hint.
   - Rebuilt `ShareDialog` and `RailP2PFlyout` around Auto-Ready host + mDNS, Step 1 (page + Page/Branch + Edit-together/View-only pills), Step 2 (1-click nearby device invite + 1-click join for nearby shared pages), QR code + Windows Nearby Share row, and collapsed-by-default IP accordion.
   - Added 18 new P2P localization keys across all 12 languages via `tools/strings/part2-p2p-simple-ux.json`.
4. **Verification:** Release build (`0` errors, `0` warnings), `Skalda.Core.Tests` **828/828**, `Skalda.ViewModels.Tests` **276/276**, `Skalda.Setup.Tests` **22/22**, 3x consecutive `P2PRealNetworkE2ETests` + `CrossPlatformP2PParityTests` (**7/7 × 3**), and live `Skalda.UI.Tests` UIA suites **18/18**; hygiene check verified `0` forbidden strings and no `.verify-shots/`.

## Stage 30 — Permanent `LeftActivityRail`, 2-Tier Floating Card Stack, Readable Tonal Plates, `1×1 px` Micro-Grain, `SkaldaMotion` & Settings Overhaul (Part 1/2) ✅ (2026-12-17)

1. **Permanent `LeftActivityRail` (`48 DIP`) + 100%-Height `WorkspaceTreePane` (`MainWindow.xaml`, `MainWindow.Sidebar.cs`, `RailP2PFlyout.cs`, `CoverGeometry.cs`):**
   - Replaced separate horizontal top (`SidebarTogglePlate`) and bottom (`SidebarFooterCard`) sidebar bars with a permanent `48 DIP` vertical `LeftActivityRail` (`X = 8..56 DIP`, `CornerRadius = 10 DIP`, `1 DIP` tonal rim, `5 DIP` inner padding -> exact `36×36 DIP` slots) grouping Toggle, Search (`Ctrl+P`), Nearby/P2P (`RailP2PButton` + live green dot + `RailP2PFlyout`), and Templates at the top, and Trash, Settings (`Ctrl+,`), and Profile/Avatar at the bottom.
   - Dedicated `WorkspaceTreePane` (100% height) right of the rail to Favorites, Workspace tree, and Shared over network; collapsing/expanding the tree animates smoothly (`200 ms`) while `LeftActivityRail` and all 7 icons stay 100% stationary (`ΔX = 0, ΔY = 0`), preserving strict 3-layer Z-order under Settings/Search/Trash overlays.
2. **2-Tier Card Stack Elevation & Zero White Corner Pixels (`MainWindow.Surface.cs`, `PageView.xaml`, `PageView.xaml.cs`):**
   - Eliminated white anti-aliasing fringe pixels on `ContentSheet`'s `10 DIP` top-left rounded corner under an inactive first tab when the active tab has a cover: `PageHost.Background` now adopts opaque `PageView.ComputeCoverBackingColor` while white/palette `PageBodySurfaceBacking` starts strictly below the cover (`Y = 264 DIP`).
   - Upgraded Tier-1 levitation to a 2-layer Composition `DropShadow` (`Blur = 34, OffsetY = 4` ambient + `Blur = 26, OffsetY = 10` key) hosted in `ShellLayer`'s `ShadowReceiver` (clipped left at `56 DIP`), fading smoothly across the `8 DIP` left `ShellOuterGap` corridor without sharp `X = 0` cutoff and without smudging `LeftActivityRail`.
   - Added Tier-2 card-stack occlusion (`InactiveTabOcclusionLayer` clipped inside inactive `TabSpine` + seamless `CompositionLinearGradientBrush` continuation onto inactive `+16 DIP` `TabTailHost` tails) and disabled `UseSystemFocusVisuals` on `TabViewItem` so active spines keep exact `ΔX = 0 px` in both Light and Dark themes.
3. **Readable Tonal Plates & `1×1 px` Micro-Grain (`AdaptiveContrastEngine.cs`, `PaperTexture.cs`, `PaperLayer.cs`, `ColorWheel.cs`, `AppSettings.cs`):**
   - Increased hue-preserving OKLCH lightness separation in `ComputeTonalShellPlate` (`-0.09 L` at `82%` alpha in Light, `+0.10 L` at `78%` alpha in Dark) and added `ComputeTonalPlateBorder` (`1 DIP` tonal rim, `alpha ~ 0.106–0.12`).
   - Set `PaperTexture = false` and `ThemeSpec.Grain = 0.0` by default; replaced blotchy pulp/fibre noise with seamless high-frequency `1×1 px` monochrome high-pass micro-grain capped at `1.5–3%` opacity (`0.022` Light / `0.018` Dark).
4. **Unified `SkaldaMotion` GPU Animations (`MotionTokens.cs`, `Motion.cs`, `Toolbar.cs`, `BlockView.xaml.cs`, `PageEditorView.xaml.cs`, `MainWindow.PageHost.cs`):**
   - Unified durations (`160–220 ms`) and `Decelerate = (0.16, 1.0, 0.3, 1.0)` ease-out curve with zero hover timers and full `UISettings.AnimationsEnabled` compliance (`Motion.HoverReveal` on cover actions, block `+`/`⋮⋮` gutters, and tab `×` close buttons; `Motion.ContentSwitch` on tab switches and newly inserted blocks; scale micro-feedback on shell buttons).
5. **Settings Redesign & 6-Category Audit (`SettingsCard.cs`, `SettingsView.xaml`, `SettingsViewModel.cs`, `AccountsPanel.cs`, `P2PViewModel.cs`, `DatabaseViewModel.cs`, `DatabaseView.cs`):**
   - Rebuilt all Settings pages on a unified Windows 11 `SettingsCard` component (left `16×16` outline `PathIcon` + title + description, right vertically-centered control), aligning Storage backup `NumberBox` cards and adding `OpenBackupFolderCommand`.
   - Populated `FirewallStatusCard` on every Settings open with live OS status and working UAC shield / Copy admin parameters actions (without cold-startup firewall probing when P2P is off), aligned `DeviceName`, and grouped `Port` (default `47820`) + `Direct IP:Port` into `AdvancedNetworkExpander`.
   - Wired `WeekStartIndex` and `Clock24` live into `DatabaseViewModel` / `DatabaseView` calendar views and `General & Language`, removing the two unimplemented stub categories (`Calendar & Notifications`, `AI Assistant`) while keeping `AppSettings` JSON serialization backward-compatible. Added 27 localized keys across all 12 languages.
6. **Verification:** Release build (`0` errors, `0` warnings), `Skalda.Core.Tests` **821/821**, `Skalda.ViewModels.Tests` **271/271**, `Skalda.Setup.Tests` **22/22**, live `Skalda.UI.Tests` shell/corner/settings suites **19/19**, plus visual inspection of all 5 `.verify-shots/` screenshots (`01_light_rail_and_floating`, `02_dark_rail_collapsed`, `03_corner_zoom_6x`, `04_settings_network_and_storage`, `05_noise_on_vs_off`).

## Stage 29 — Index Card Stack Tab & `ContentSheet` Physics (`v0.2.3-alpha.1`) ✅ (2026-12-08)

1. **Index Card Stack (`MainWindow.xaml`, `MainWindow.Surface.cs`, `MainWindow.TabCover.cs`, `MainWindow.xaml.cs`):**
   - Set explicit `WorkArea` Z-order: `ShadowReceiver` (`0`) < `PageTabs` (`1`, horizontally clipped to `[0, WorkArea.ActualWidth]`) < opaque `PageHost` / `EmptyPageSurface` (`2`, `Alpha = 255`) < `TabPaper` (`3`).
   - Kept `TabViewItem` layout/UIA height at exact `52 DIP` (`Y = 8..60`) while attaching a `+16 DIP` GPU Composition `SpriteVisual` tail (`TabTailHost`, `Offset.Y = 52`, `Height = 16`, inside `TabListView` `Padding="0,8,0,16"`) extending behind `PageHost` (`Y = 60..76`) for every tab (solid, custom palette, Zen translucent, and covered tabs).
   - Eliminated the `1–2 px` left-edge overhang (`ΔX = 0 px`) by explicitly setting `TabViewItem.Margin="0"`, collapsing all `LeftBottomBorderLine` borders across `TabContainerGrid` and `TabScrollViewerStyle`, zeroing `_tabScroller.Margin`/`Padding` and `_tabScrollContent.Padding`, and fixing the test's `yBelow` scan coordinate below the `10 DIP` rounded arc (`14 DIP`).
2. **Pixel & 6x Visual Verification (`WorkspaceCornerAndTabFlushUiTests.cs`, `DESIGN_SYSTEM.md`):**
   - Tightened `AssertPixelFlushAtSeam` to strict `|TabLeftPixelX - SheetLeftPixelX| == 0 px`, added `10×10` corner-pocket pixel checks (matching 1st inactive tab color, zero window backdrop) + zero bleed-through at `Y = SheetTop + 8 DIP`, and added `ColoredDarkZenTheme_InactiveFirstTabTail_FillsCornerPocket_WithZeroLeftDelta`.
   - Visually verified all 4 `6x`-zoom crops (Light active Tab 2, Light active Tab 1, Colored Dark Zen active Tab 2, Dark active Tab 1 + collapsed rail), caught and fixed a `2 DIP` alpha double-blend band on translucent Zen tabs (`Offset.Y = 50 -> 52`), and removed `.verify-shots/`.
   - Documented the Index Card Stack rule in `DESIGN_SYSTEM.md`.
3. **Verification:** Release build (`0` errors, `0` warnings), `Skalda.Core.Tests` **819/819**, `Skalda.ViewModels.Tests` **270/270**, `Skalda.Setup.Tests` **22/22**, and `Skalda.UI.Tests` non-`SendInput` UIA suites **44/44** (including `WorkspaceCornerAndTabFlushUiTests` **6/6**, `WorkspaceGeometrySymmetryUiTests` **3/3**, `TabCoverRenderingUiTests` **3/3**).

## Stage 28 — Monolithic Shell Refactor, Unified 10 DIP Corners, OKLCH Tonal Plates & P2P/Test Stabilization (`v0.2.2-alpha.1`) ✅ (2026-12-08)

1. **Monolithic shell & visual verification (7 screenshots):** Consolidated `SidebarRoot` (3-row docked/52 DIP rail), strict 3-layer Z-order (`ThemeLayer` < `ShellLayer` < `OverlayHost`), unified `CoverGeometry.ShellCornerRadius = 10 DIP` / `ShellInnerCornerRadius = 6 DIP`, `AdaptiveContrastEngine.ComputeTonalShellPlate` OKLCH tonal plates, custom `TabViewItem` spine without sharp corner triangles or startup jump (`ΔX = 0 px`), responsive `ResponsiveDatabaseToolbar` without clipped view names, and hidden empty language indicators in `SettingsView`. Verified visually across all 7 frames (`01_dark_themed_expanded` through `07_db_views_bar`) and removed `.verify-shots/`.
2. **Stability & test fixes:**
   - Fixed `PaperLayer.ApplyClip` WinUI 3 `0x80004002` (`E_NOINTERFACE`) crash by clearing `UIElement.Clip` when applying Composition `CreateRectangleClip`.
   - Fixed `P2PCoordinator` outgoing-session race (`_pendingOutgoingSessions`), synchronized `CrdtWorkspaceBridge` via `Vault.InTransaction` (`SyncRoot`), and propagated `change.Pages` (`SetPageMeta`) in `OnWorkspaceChanged` (`P2PRealNetworkE2ETests` 3/3 stable across 3 consecutive runs).
   - Updated `WorkspaceCornerAndTabFlushUiTests` for `ShellCornerRadius = 10 DIP`, kept `CollabSwitch` visible/disabled in anonymous sessions (`SettingsView.xaml`, `SettingsFlowTests`), and added `ShellDesignTokensTests` + `ShellRefactorRegressionUiTests`.
3. **Verification:** Release build (`0` errors, `0` warnings), `Skalda.Core.Tests` **819/819**, `Skalda.ViewModels.Tests` **270/270**, `Skalda.Setup.Tests` **22/22**, and `Skalda.UI.Tests` non-`SendInput` UIA suites **53/53** passed (hardware `SendInput` tests remain blocked only by Windows UIPI in the restricted desktop token).

## Stage 24 — Deep performance optimization, legal/privacy audit & first public alpha (`v0.7.0-alpha.1`) ✅ (2026-11-29)

1. **Instant tab switching & UI optimizations (`MainWindow.PageHost.cs`, `MainWindow.xaml`, `MainWindow.Surface.cs`, `CoverPaint.cs`, `PageView.xaml.cs`):**
   - Replaced `TabView.TabItemTemplate`'s full `PageView` teardown/recreation on every tab switch with an LRU pool (`PageHost`, up to 12 cached `PageView` instances) toggling `Visibility`/`IsHitTestVisible` in 1 frame without `Loaded`/`Unloaded`, `ItemsRepeater` reconstruction, or `DatabaseView` rebuilds; closed/evicted tabs unhook `Tab = null` cleanly.
   - Removed the global `PageTabs.LayoutUpdated` shadow/geometry storm in `MainWindow.Surface.cs`, keeping targeted `SizeChanged` / collection / selection updates.
   - Added a 24-entry LRU decoded `BitmapImage` cache in `CoverPaint.PictureSource` and bounded `PageView` cover decoding to `decodeWidth: 1280`.
2. **Core & ViewModel optimizations (`AdaptiveContrastEngine.cs`, `SidebarViewModel.cs`, `PerfProbe.cs`):**
   - Added bounded memoization caches for `AdaptiveContrastEngine.SelectBestInk` and `AdaptAccentForContrast`.
   - Replaced `O(N)` full-tree iteration in `SidebarViewModel.UpdateActive()` with `O(1)` old/new node updates.
   - Added `PerfProbe.TabSwitchAndMemoryLeakCheck` verifying 100 VM tab switches (`0.001 ms/switch`) and 60 open/close cycles (`0/40` closed tabs retained).
3. **Legal, privacy & deterministic build (`LICENSE`, `THIRD-PARTY-NOTICES.md`, `Directory.Build.props`, `README.md`):**
   - Added root MIT `LICENSE` and complete `THIRD-PARTY-NOTICES.md` auditing all direct/transitive NuGet packages, Windows App SDK runtime, test-only packages, and original/procedural assets.
   - Enabled `ContinuousIntegrationBuild=true` and `PathMap` for Release builds in `Directory.Build.props` so compiled binaries/PDBs contain zero local machine paths.
   - Updated `README.md` for external users (system requirements, Installer/Portable steps, Public Alpha & AI-assisted development disclosures).
4. **Verification & release:**
   - Release build (`dotnet build Skalda.sln -c Release`): `0` warnings, `0` errors.
   - `Skalda.Core.Tests`: **801 passed**; `Skalda.ViewModels.Tests`: **267 passed**; `Skalda.Setup.Tests`: **21 passed**; `Skalda.UI.Tests` non-`SendInput` UIA suite verified.
   - Cleaned 15 prior internal/pre-alpha releases and tags on GitHub without altering `main` history, and published `v0.7.0-alpha.1`.

## Stage 23 — Short tab titles, isolated active tab fill, shadow-free left gap contour & header button contrast (`v0.6.5`) ✅ (2026-11-26)

Visual craft and regression fixes published as **`v0.6.5`**:

1. **Short tab title display & overflow adaptation (`MainWindow.TabScroll.cs`, `MainWindow.Surface.cs`, `MainWindow.xaml.cs`):** Replaced the self-locking `item.ActualWidth <= 92` rule in `UpdateCompactTabHeader` with strip-capacity overflow calculation (`_isTabStripCompact` true only when `available / count < 96 DIP`), raised comfortable minimum width to `104 DIP` when free strip space exists (never prematurely collapsing short titles like `kzkz` to `68 DIP`), kept `MaxWidth = 210 DIP` natural growth, and hooked title/size updates across tab renames and container binding.
2. **Coverless uncolored active tab isolation (`MainWindow.Surface.cs`, `MainWindow.TabCover.cs`, `MainWindow.xaml.cs`):** Fixed `TabViewItem.Unloaded` and container recycling (`DataContextChanged`) so closed/recycled tabs cleanly remove `SkaldaTabCover` layers and `_coverPathFills` entries, wrote `TabViewItemHeaderBackground*` into container `ThemeDictionaries`, and painted uncovered active `TabContainer.Background` + `SelectedBackgroundPath.Fill` identically with opaque `PageSurface.Active` (zero Zen gradient or sibling cover bleed; `ΔRGB <= 1` vs `ContentSheet`).
3. **Clean sheet separation without shadow bleeding into `ShellOuterGap` (`MainWindow.Surface.cs`, `MainWindow.xaml`, `AdaptiveContrastEngine.cs`):** Clipped `ShadowReceiver.Clip` strictly at `X >= 0` (`Rect(0, 56, ...)`), replaced omnidirectional `48 DIP` dark halos with subtle downward-only key elevation (`OffsetY = 2`, `Blur <= 6`, `Opacity <= 0.12` Dark / `0.05` Light), and added a subtle `1 DIP` adaptive perimeter contour (`SheetRimHost` / `SheetRimPath` computed by `AdaptiveContrastEngine.ComputeSheetBorderStroke`) notched cleanly under the active tab for `0 px` continuity.
4. **Adaptive contrast on `Add icon` / `Add cover` (`PageView.xaml`, `PageView.xaml.cs`, `ThemeResolver.cs`, `Toolbar.cs`, `AdaptiveContrastEngine.cs`):** Computed resting secondary ink (`>= 4.5:1`) and hover/focus primary ink (`>= 7.0:1`) via `AdaptiveContrastEngine.ComputeHeaderActionControlPalette`, removed XAML `{ThemeResource}` freeze overrides, and kept inner glyphs/labels synchronized across Dark, Light, and custom page backgrounds. Also resolved an async continuation race in `IdentityViewModel.RefreshFromDirectoryAsync` (`OnUiAsync`).
5. **Verification & Tests:**
   - Release build (`dotnet build Skalda.sln -c Release --no-restore`): `0` warnings, `0` errors.
   - `Skalda.Core.Tests`: **801 passed** (`0` failed, `0` skipped); `Skalda.ViewModels.Tests`: **266 passed** (`0` failed, `0` skipped); `Skalda.Setup.Tests`: **21 passed** (`0` failed, `0` skipped).
   - `Skalda.UI.Tests` non-`SendInput` suite (`V065PolishUiTests` 3/3, `V064PolishUiTests` 6/6, `WorkspaceGeometrySymmetryUiTests` 3/3, `SidebarFooterCardUiTests` 4/4, `CoverHeaderContinuityUiTests` 3/3, `ThemeContrastUiTests` 3/3, `AlphaPolishUiTests` 5/5, `ContentFlowUiTests` 4/4, `WorkspaceCornerAndTabFlushUiTests` 5/5, `TabCoverRenderingUiTests` 3/3, `SidebarCollapsedAlignmentUiTests.TheRail*`, `LayoutOverlapUiTests.SidebarFooter*`, `SessionRestoreUiTests`, `StorageAndTransferUiTests` 2/2, `AccountSwitcherUiTests.ProtectedProfile_WrongPassword*`, `SettingsFlowTests` non-input 4/4, `ResolutionAuditTests.LayoutMode*` 7/7, `UiPolishRegressionTests` UIA 5/5, `VisualPolishUiTests` UIA 2/2): **63 passed** (`0` failed, `0` skipped). Hardware `SendInput` tests remain blocked by Windows UIPI (`Win32Exception: Отказано в доступе`) in this desktop token.

## Stage 22 — Unified outer gaps, OKLCH AdaptiveContrastEngine, timerless hover, overlay scrollbar, HEX/RGB picker & Zen Settings (`v0.6.4`) ✅ (2026-11-26)

Visual craft, interaction responsiveness, adaptive contrast, and shell geometry release published as **`v0.6.4`**:

1. **Unified shell outer geometry (`CoverGeometry.ShellOuterGap = 8 DIP`):** Established `ShellOuterGap = 8` DIP (`SkaldaSpacing.xaml` `SkaldaShellOuterGap`) as the single source of truth across bottom, right, left, and top gaps around `ContentSheet`, `TitleRightPlate`, `SidebarTogglePlate`, `SidebarFooterCard`, and `Sidebar`. Raised `TitleBarHeight` / `SkaldaTitleBarHeight` to `60 DIP` (`8 + 44 + 8`), `TabReach` / `TabViewItemMinHeight` to `52 DIP`, and `CollapsedRailWidth` to `52 DIP` (`8 + 44`), stretched expanded `SidebarTogglePlate` symmetrically across `[8 .. SidebarWidth - 8]`, and updated `LayoutOverlapUiTests`.
2. **Timerless cursor-bounds hover policy (`GEMINI.md`, `BlockView`, `PageEditorView`, `PageView`):** Added the project-wide zero-timer cursor-bounds hover rule to `GEMINI.md` (sole permitted timer: wheel post-scroll scrollbar fade). Removed `DispatcherQueueTimer` hide delays (`_gutterHideTimer`, `ScheduleGutterHide`) from `BlockView`, added continuous Row-0 `RowHitSurface` (`Border`), and added single-row pointer tracking (`_hoveredRow`) in `PageEditorView` so `+` / `⋮⋮` handles appear exclusively on the single hovered or menu-active row.
3. **Guaranteed `+` block insert popup light-dismiss (`PageEditorView`, `PageEditorViewModel`):** Enabled `PickerPopup.IsLightDismissEnabled="True"`, synced `Closed` with `PageEditorViewModel.DismissPickers()`, and added root / `InputNonClientPointerSource` outside-bounds `PointerPressed` dismissal.
4. **Hover-revealed centered cover/header actions (`PageView`):** Kept `PageActionsPlate` hidden at rest (`Opacity = 0, IsHitTestVisible = false`), revealing on live pointer hover over the visible cover (or upper header band without cover), open action Flyouts, or focus; centered vertically on the visible cover window (`34 DIP` top/bottom clear on `[0..272]`) and horizontally beneath `WindowMaximizeButton` (`□`), synced on scroll via `TranslateTransform.Y`.
5. **Uniform uncolored inactive tabs, strip removal & no-scrim active tabs (`MainWindow.TabCover.cs`, `MainWindow.xaml`, `PageTabViewModel`):** Fixed `KeepContainerClear` to clear stale local `Panel.BackgroundProperty` on deselection so uncolored inactive tabs share identical theme fill, removed `TabColorStrip`, prioritized `CoverImagePath` before `Cover` with normalized `color:#RRGGBB` persistence for immediate live updates, and eliminated dark scrim dimming on active solid/gradient cover tabs via `AdaptiveContrastEngine.ComputeActiveNoScrimTabStyle`.
6. **WCAG AA & OKLCH `AdaptiveContrastEngine` (`Core/Theming/AdaptiveContrastEngine.cs`):** Implemented Porter-Duff surface compositing, `SelectBestInk`, hue-preserving OKLCH lightness adaptation (`AdaptAccentForContrast` enforcing `>= 4.5:1` text and `>= 3.0:1` UI contrast), and `ComputeScrollbarThumb`, wired into rich text (`RichTextBridge` preserving canonical tokens via `ConditionalWeakTable`), blocks (`Bind`, `BlockView`), database chips (`DbUi`), active cover tabs, scrollbars, and Settings controls without mutating stored data.
7. **Fluent 2 overlay scrollbar (`Helpers/OverlayScrollBar.cs`, `App.xaml`):** Replaced default scrollbars with a zero-footprint (`0 DIP` layout width, `Margin="-16,0,0,0"`) implicit `ScrollBar` without arrows or permanent track (`4 -> 6 DIP` pill thumb), resting at `Opacity = 0` and revealing within `28 DIP` of viewport edges or during active scrolling with contrast-adaptive thumb colors.
8. **Palettes & HSV/HEX/RGB custom picker (`Views/CustomColorPicker.cs`, `CoverPicker`, `PageColorPicker`, `PageColors`, `CoverTone`):** Reordered `CoverPicker` (Colors tab before Gradients), softened 16 `CoverColors` and 16 `CoverGradients.All` presets, tuned Dark `PageColors` differentiation (`L = 0.305` / `0.265`, `C <= 0.058`), embedded `CustomColorPicker` (2D Spectrum + Hue + `#RRGGBB` + `R/G/B` inputs) into both pickers, and added 8 localization keys across all 12 languages.
9. **Transparency, softened shadows, animated sidebar & Zen Settings (`MainWindow.Appearance.cs`, `MainWindow.Surface.cs`, `MainWindow.Sidebar.cs`, `SettingsView.xaml.cs`):** Balanced transparent acrylic clarity with `DisableTransparency` solid fallback, softened `ShadowSpecs` / `TabShadowSpecs`, smoothed sidebar open/close width transitions via `CompositionTarget.Rendering`, and synchronized Settings panels, cards (`StorageStatusCard`, `AnimationPreview`), toggles, sliders, buttons, and borders to the active Zen palette.
10. **Verification & Tests:**
    - Release build (`dotnet build Skalda.sln -c Release --no-restore`): `0` warnings, `0` errors.
    - `Skalda.Core.Tests`: **793 passed** (`0` failed, `0` skipped); `Skalda.ViewModels.Tests`: **266 passed** (`0` failed, `0` skipped); `Skalda.Setup.Tests`: **21 passed** (`0` failed, `0` skipped).
    - `Skalda.UI.Tests` non-`SendInput` suite (`V064PolishUiTests` 6/6, `WorkspaceGeometrySymmetryUiTests` 3/3, `SidebarFooterCardUiTests` 4/4, `CoverHeaderContinuityUiTests` 3/3, `ThemeContrastUiTests` 3/3, `AlphaPolishUiTests` 5/5, `ContentFlowUiTests` 4/4, `WorkspaceCornerAndTabFlushUiTests` 3/3, `TabCoverRenderingUiTests` 2/2, `SidebarCollapsedAlignmentUiTests.TheRail*`, `LayoutOverlapUiTests.SidebarFooter*`, `SessionRestoreUiTests`, `StorageAndTransferUiTests` 2/2, `AccountSwitcherUiTests.ProtectedProfile_WrongPassword*`, `SettingsFlowTests` non-input 4/4, `ResolutionAuditTests.LayoutMode*` 7/7, `UiPolishRegressionTests` UIA 4/4, `VisualPolishUiTests` UIA 2/2): **56 passed** (`0` failed, `0` skipped). Hardware `SendInput` (`Mouse.Click`/`Mouse.Scroll`/`Kbd.Type`) UI tests remain blocked in the restricted desktop token by Windows UIPI (`Win32Exception: Отказано в доступе`).

## Stage 21 — Sidebar glare fix, symmetric top plates, flush first tab & unified right header pill (`v0.6.3`) ✅ (2026-11-26)

Visual-craft and layout pass closing right-edge glare on `SidebarFooterCard`, top-inset asymmetry on `SidebarTogglePlate`, the `1 DIP` step at the leftmost tab/sheet/cover seam, and unframed top-right chrome controls:

1. **Matte glare-free `SidebarFooterCard` (`ΔRGB <= 1`):** Switched `SidebarFooterCard`, `SidebarTogglePlate`, and header chrome plates to opaque (`Alpha = 255`) `SolidColorBrush` fills via static `SkaldaShellPlateBackground` (`#FFEAEAEA` Light / `#FF2C2C2C` Dark in `App.xaml`) and region-averaged OKLCH `OpaquePlateForRegion` in Zen gradient palettes (`MainWindow.Appearance.cs`), hardened `ThemeResolver.RestoreThemedSurface` and `Toolbar.Subtle` (`Shell`) to zero out `ControlElevationBorderBrush`, reveal, and button border brushes across `ThemeDictionaries`, and clipped `ShadowReceiver` in `MainWindow.xaml` (`Rect(-8, -8, size.Width + 16, size.Height + 16)`) so `ContentSheet` `DropShadow` cannot bleed across `Splitter` near `SettingsButton`.
2. **Symmetric `8 DIP` top-left pill & aligned `TitleBar` strip:** Increased `SkaldaTitleBarHeight` / `TitleBarHeight` (`48 -> 56 DIP`), `CoverGeometry.TabReach` (`40 -> 48 DIP`), and `TabViewItemMinHeight` (`48 DIP`), updating `SidebarTogglePlate` (`Margin="8,8,0,0"` open, `0,8,0,0` in top rail with `SidebarTopSpacer.Height = 40`) so top and left margins match `8 DIP` symmetrically at `44 DIP` pill height.
3. **Flush leftmost tab spine (`ΔX = 0`, `<= 0.5 DIP`):** Eliminated the `1 DIP` horizontal sheet rim (`_sheet.BorderThickness = 0`, `TabViewItemBorderThickness = 0`, `TabViewSelectedItemBorderThickness = 0`), tightened `FlushTabStripStart` to `<= 0.1`, updated `PlaceTabPaper` and `TabCoverFrame` coordinates (`TabStripActions` `Margin="4,14,0,0"`), and exposed `CoverArea` and `ContentSheet` as `h:CardGrid` UIA peers in `Views/PageView.xaml`.
4. **Unified right header button pill (`TitleRightPlate`):** Wrapped `Undo`, `Redo`, `WindowMinimizeButton`, `WindowMaximizeButton`, and `WindowCloseButton` in `TitleRightPlate` (`CardGrid`, `Margin="0,8,0,0"`, `Padding="4"`, `CornerRadius="8"`, `BorderThickness="0"`, `36×36 DIP` slots, `PageActionsPlate` centered under `WindowMaximizeButton`), added `shell.rightPlate` across all 12 languages via `tools/strings/v063-ui-polish.json`, and updated `MainWindow.TitleBar.cs` + `MainWindow.TabScroll.cs` so window dragging and Windows 11 Snap Layouts work via `InputNonClientPointerSource`.
5. **Verification & Tests:**
   - Release build (`dotnet build Skalda.sln -c Release`): `0` warnings, `0` errors.
   - `Skalda.Core.Tests`: **771 passed** (`0` failed, `0` skipped); `Skalda.ViewModels.Tests`: **266 passed** (`0` failed, `0` skipped); `Skalda.Setup.Tests`: **21 passed** (`0` failed, `0` skipped).
   - `Skalda.UI.Tests` targeted non-`SendInput` polish/pixel/geometry suite (`SidebarFooterCardUiTests` Dark/Light expanded & rail `ΔRGB <= 1`, `WorkspaceCornerAndTabFlushUiTests` `|FirstTab.Left - ContentSheet.Left| <= 0.5 DIP` & `CoverArea.Left`, `AlphaPolishUiTests`, `WorkspaceGeometrySymmetryUiTests`, `SidebarCollapsedAlignmentUiTests.TheRail*`, `ThemeContrastUiTests`, `CoverHeaderContinuityUiTests`, `TabCoverRenderingUiTests.TheCover*`, `UiPolishRegressionTests` UIA checks): **27 passed** (`0` failed, `0` skipped). Hardware `SendInput` input tests remain blocked only by OS UIPI under the automated agent token.

## Stage 20 — Light theme, full top-bar Zen chrome, search button, vertical cover actions & password dialog (`v0.6.2`) ✅ (2026-11-26)

Publishing via `scripts/release-milestone.ps1` as release `v0.6.2` on `SayoMind/skalda`.

**1. Light ↔ Dark synchronization, WCAG AA contrast & ResourceDictionary brush isolation:**
- Added `ThemeResolver.cs` + explicit `Light`/`Dark` tokens (`TextFillColor*`, `ButtonForeground*`, `TextControl*`, `ApplicationForegroundThemeBrush`, matte `SkaldaPlateFill`) in `App.xaml` so dynamic Light ↔ Dark switches update immediately regardless of OS startup theme, without `StaticResource` freeze.
- Eliminated WinUI 3 `ResourceDictionary` shared-`SolidColorBrush` ownership collisions (`COMException 0x800F0902` in `MainWindow.Surface`, `ThemeResolver`, `Toolbar`, `MainWindow.TabCover`, `MainWindow.TitleBar`, `PageView`, `BlockView`, `SettingsView`, `AccountSwitcher`, `MainWindow.xaml.cs`) by cloning per-slot brushes while preserving `PageSurface.Active` for `KeepSelectedFill`.
- Added `Wcag` contrast helpers (`AaUiComponent = 3.0`, `CompositeOver`, `BestTextColor`, `ComputeAdaptivePalette`, `AdaptiveControlPalette`) across colored tabs, page backgrounds, covers, Zen gradients, `PageColorPicker`, `RichEditBox` TOM runs/placeholders, `DbUi`, `AccountSwitcher`, `AccountsPanel`, `ProfileEditorView`, `AvatarView`, `EmojiPicker`, `PhotoCropDialog`, and `SettingsView` (`SectionTitle` + `SyncThemeVisuals` + `NavPane`).

**2. Full top-bar Zen theme & adaptive chrome contrast:**
- Collapsed `ContentVeil` even in `GradientZone.Frame` so Zen gradients extend behind all tabs, `+`, `Undo`/`Redo`, and custom caption buttons (`—`, `□`, `×`), adapting left/center/right chrome and inactive tab foregrounds cleanly (`MainWindow.Appearance.cs`, `MainWindow.Surface.cs`).

**3. Search button redesign pairing with sidebar toggle (`MainWindow`):**
- Replaced the pseudo-textbox search field with a `36×36 DIP` `Toolbar.Kind="Shell"` `SidebarSearchButton` (`Ctrl+P` tooltip) inside `SidebarTogglePlate` alongside `SidebarToggleButton` (`8 DIP` horizontal gap expanded, vertical stack centered in the `56 DIP` collapsed rail) and added it to `TitleBarInteractiveElements()`.

**4. Vertical scrollable cover/page action bar aligned under `□` (`PageView`, `ShellGrid`):**
- Converted `PageActionsGrid`/`PageActionsPlate` (`Width=44`, 5 vertical buttons + compact comment count badge) and moved it inside `Scroller` (`SheetHost`) so it scrolls naturally with page content, aligned horizontally under `WindowMaximizeButton` (`ShellGrid.MaximizeCenterFromTrailing`) and centered vertically on the `220 DIP` cover window (`h:Loc.AutomationName="cover.sectionTitle"` on `CoverSpacer`) or top-right with header clearance when no cover is present, with live `PageActionsPlate` Light/Dark/cover/paper resync (`ApplyHeaderPlates`).

**5. Collapsed rail symmetry, matte plates & spacing audit:**
- Centered `SidebarTogglePlate` (`Width=44`) and `FooterCard` symmetrically (`<= 1 DIP` left/right margin delta) inside the `56 DIP` collapsed rail, stripped `BorderThickness="1"` / `ControlElevationBorderBrush` specular top edge glow (`Toolbar.Plate`), and audited `4 / 8 / 12 DIP` rhythm across sidebar tree `+` (`32×32`), footer, header, Settings (`Spacing` `-10` → `-8`), and dialogs.

**6. Inline wrong-password validation (`IdentityService`, `IdentityViewModel`, `DialogService`):**
- Added `IIdentityService.VerifyPin` and `PromptPinAsync` validation delegate: wrong PINs keep `ContentDialog` open, reveal `PinErrorText` (`id.err.WrongPassword`) in red with red `PinBox` border, clear the input, refocus `PinBox` (guarding empty-string async `PasswordChanged` and invalidating UIA peers), and clear the error only when new typing begins.

**7. Localization & verification:**
- Added `id.pinEnter`, `id.err.WrongPassword`, `shell.topPlate` across all 12 languages via `tools/strings/v062-ui-polish.json`.
- Verified before `0.6.2` version bump (`Skalda.sln -c Release`: 0 warnings, 0 errors): `Skalda.Core.Tests` 771/771, `Skalda.ViewModels.Tests` 266/266, `Skalda.Setup.Tests` 21/21, and non-`SendInput` UIA suites in `Skalda.UI.Tests` **72/72 passed** (Batch 1: 57/57 including `ResolutionAuditTests` 36/36, `ThemeContrastUiTests` 3/3, `CoverHeaderContinuityUiTests` 3/3, `AccountSwitcherUiTests.ProtectedProfile_WrongPassword`, `WorkspaceGeometrySymmetryUiTests` 3/3, `SidebarFooterCardUiTests` 2/2, `AlphaPolishUiTests` 4/4, `SidebarCollapsedAlignmentUiTests.TheRail*`, `UiPolishRegressionTests` 2/2, `SettingsFlowTests` 2/2; Batch 2: 15/18 passed with `LaunchTests`, `LanguageCycleTests`, and `AccessibilityTests.MainScreens_HaveNoUnnamedControls` blocked only by OS UIPI `SendInput` `Отказано в доступе` in the restricted agent token).

## Stage 19 — Post-Stage-4 UI/UX craft polish (`v0.6.1`) ✅ (2026-11-26)

Published via `scripts/release-milestone.ps1` as release `v0.6.1` on `SayoMind/skalda`.

**1. Full-height continuous paper texture (`PaperLayer`, `PageView`):**
- Replaced fixed/initial viewport height clipping with dynamic `UpdateContentSheetMinHeight()`, `Paper.EnsureCoverage(...)`, and incremental tile row growth in `PaperLayer.cs`, guaranteeing 100% continuous `256×256` tile coverage from top to bottom across short and multi-screen scrollable pages, covers, and window resizes.

**2. Rock-solid `+` block insert hover (`BlockView`):**
- Eliminated the horizontal hit-test dead zone between block content and the left gutter by making `Gutter` + `ContentGrid` one continuous `Background="Transparent"` pointer zone with `8 DIP` inner gutter padding, a `150 ms` `DispatcherQueueTimer` hide debounce, and state retention while hovered, focused, or holding insert menus open.

**3. Right-grid `×` alignment & custom vector window caption buttons (`ShellGrid`, `MainWindow`, `PageView`):**
- Replaced system title bar caption chrome (`TitleBarHeightOption.Collapsed`) with custom `36×36 DIP` vector `PathIcon` buttons (`win-minimize`, `win-maximize`, `win-restore`, `win-close` generated in `IconData.g.cs`) registered via `InputNonClientPointerSource`, matching Windows 11 Close red hover/press feedback.
- Unified `ShellGrid` (`Slot = 36`, `ColumnSpacing = 4`, live `TrailingEdgeOffset` measured against `WindowCloseButton`) and `AlignToShellGrid` (measuring in `RootGrid` space so `UiZoom = 4.0` simulated 16K viewports stay exact) plus collapsible `0`-comment badge padding so `PageMenuButton` (`⋯`) aligns flush with `WindowCloseButton` (`×`).

**4. Unified Page Appearance flyout (`PageColorPicker`, `CoverPicker`, `PageView`):**
- Consolidated page background colors/hex customization and cover management (colors, gradients, patterns, upload, inline offset slider / reposition, remove) into one flyout on `PageColorButton`, removing the redundant `CoverActions` cover overlay plate.

**5. Compact sidebar & evenly distributed footer (`MainWindow`, `Bind`):**
- Tightened `FavoritesList` (`Height="28"`) and tree row heights (`28 DIP` grid + `0,1,0,1` presenter padding), increased separation before `WorkspaceHeader` (`Margin="12,10,4,4"`), and switched open-sidebar `FooterIcons` to equal `1*` columns filling `FooterCard`.

**6. Compact 68 DIP tabs, wheel scrolling & zero bottom gap (`MainWindow.TabScroll.cs`, `MainWindow.Surface.cs`):**
- Reduced tab minimum width to `68 DIP` (adaptive `MaxWidth` in `[68, 210]`, collapsing `TabTitleText` below `92 DIP` while retaining `ToolTip`), hid custom and built-in scroll arrows/containers (`ScrollDecreaseButtonContainer`, `ScrollIncreaseButtonContainer`) and `BottomBorderLine` (`1 px` seam), wired horizontal pointer-wheel scrolling and `Ctrl+PageUp`/`Ctrl+PageDown`, and guarded `FlushTabStripStart` during horizontal scroll.

**7. Borderless adaptive breadcrumbs (`PageView`, `PageTabViewModel`, `Toolbar`):**
- Replaced `BreadcrumbPlate` with lightweight borderless `HyperlinkButton` links (`Toolbar.Kind="Breadcrumb"`), removed trailing separators (`ShowSeparator = idx < ancestors.Count - 1`), switched to `10×10` `chevron-right` glyphs, and adapted text/scrim tones over page covers (`CoverToneAnalyzer`, `TabCoverStyles`).

**8. Localization & verification:**
- Added 9 localized keys (`win.*`, `page.appearance*`, `cover.*`) across all 12 supported languages and 7 end-to-end tests in `UiPolishRegressionTests.cs`.
- Release build (`Skalda.sln -c Release`): 0 warnings, 0 errors. Tests after final code edit: `Skalda.Core.Tests` 767/767, `Skalda.ViewModels.Tests` 264/264, `Skalda.Setup.Tests` 21/21, and non-`SendInput` UIA suites in `Skalda.UI.Tests` 78/78 (`ResolutionAuditTests` 36/36 from 720p to 16K + 42 UIA polish/regression/continuity cases; `SendInput`-based UI flow tests require running outside the `exebox` isolated desktop).

## Stage 18 — Hybrid storage (Local chunk index + SMB/Samba) & standalone database transfer (`v0.6.0-alpha.1`) ✅ (2026-11-25)

Published via `scripts/release-milestone.ps1` as pre-release `v0.6.0-alpha.1` on `SayoMind/skalda` (following explicit user choice of `v0.6.0-alpha.1` above the existing `v0.5.1-alpha.1` release tag).

**1. Universal storage layer (`IWorkspaceStorageProvider`) & chunk-indexed local storage:**
- Extracted `IWorkspaceStorageProvider` in `Skalda.Core/Storage/IWorkspaceStorageProvider.cs` with `LocalDiskStorageProvider` and `SmbNetworkStorageProvider`, preserving full SQLite v4+ schema compatibility and `ProfileVaultRouter` (`Users\<profile>\...`) per-profile isolation.
- Added fixed-size (`256 KiB`) chunk indexing (`AssetChunker`, `<hash>.chunks.json` atomic manifests with per-chunk SHA-256 verification and corruption detection in `Skalda.Core/Assets/AssetChunking.cs`) integrated into `AssetStore` and workspace startup, preparing for Stage 5 direct P2P block exchange.

**2. Network storage over SMB / Samba / NAS (`SmbNetworkStorageProvider`):**
- Added `SmbNetworkStorageProvider`, `IRemoteVaultChannel` / `FileSystemRemoteVaultChannel`, `DistributedVaultLock`, and `SmbCacheLayout` under `Skalda.Core/Storage/Smb/` supporting UNC (`\\server\share\vault`), mapped drives (`Z:\`), and DFS paths.
- Keeps SQLite WAL strictly inside `%LOCALAPPDATA%\Skalda\SmbCache\<vault_hash>` (never WAL directly over SMB); synchronizes atomically via `.skalda.lock` (30 s TTL, owner heartbeat, stale TTL recovery), `PRAGMA wal_checkpoint(TRUNCATE)` + `SqliteConnection.BackupDatabase` snapshot staging on background threads, and incremental `/assets` sync.
- Added Win32 `WindowsSmbConnector` (`WNetAddConnection2W`/`WNetCancelConnection2W`/`WNetGetConnectionW` + `CredWriteW`/`CredReadW`/`CredDeleteW` for Windows Credential Manager and current Windows / Samba AD session fallback), offline-cache fallback (`StorageSyncState.OfflineCache`) with automatic background recovery on reconnect and conflict preservation (`skalda.remote-conflict-*.db`), non-blocking status indicator badge (`SmbStatusBadge`) on `PageView`, and `StorageWizardView` in Settings → Storage (`Create on SMB`, `Connect SMB`, `Migrate workspace` via `StorageMigrationService` with R/W probe and copy progress).

**3. Standalone database transfer (`DatabaseTransferService`) & table attachments:**
- Added `DatabaseTransferService`, `DatabaseTransferModels`, and `DatabaseTransferExcel` (MIT `ClosedXML 0.105.0` + `DocumentFormat.OpenXml` + `SixLabors.Fonts 1.0.1` Apache-2.0): export and import across `.skaldadb.zip`, Notion `.zip` (CSV + Markdown cards + files), CSV (UTF-8 BOM), JSON, and Excel `.xlsx`.
- Entry points wired into database header `⋯` menu (`DatabaseHeaderMenuButton`), database page `⋯` menu (`PageExportDatabase`), `+ / ▾` → Database menu (`NewMenu_ImportDatabase`), and Settings → Storage (`SettingsImportDatabaseButton`, `SettingsExportDatabaseButton`).
- Interactive `DatabaseImportMappingView` lets users toggle columns, rename properties, map column types (including `Relation` target selection and `Files`), enforces `ZipLimits` zip-bomb caps and `AttachmentSafety.IsRisky` executable warnings, packages attached `Files & Media` cells into `/files/<RecordId>_<Title>/...` with SHA-256 deduplication on import into `/assets`, and strictly blocks table attachment export/import on `SmbNetworkStorageProvider` (enforced in Core, ViewModels, and disabled UI checkbox with explanatory tooltip).

**4. Localization, build & verification:**
- Translated 76 new keys + updated `about.third` license notices across all 12 supported languages, passing `LocalizationTests` and `LocalizationCompletenessTests`.
- Release build (`Skalda.sln -c Release`): 0 warnings, 0 errors. Tests: `Skalda.Core.Tests` 767/767, `Skalda.ViewModels.Tests` 264/264, `Skalda.Setup.Tests` 21/21; `Skalda.UI.Tests` UIA-pattern suites (`StorageAndTransferUiTests` 2/2, `ResolutionAuditTests` 36/36) passed (`SendInput`-based flow tests require an unlocked non-restricted desktop token).

## Stage 17 — Natural light, seamless cover, centred rail, one motion tempo, `GEMINI.md` (`v0.5.1-alpha.1`) ✅ (2026-11-25)

Published via `scripts/release-milestone.ps1` as pre-release `v0.5.1-alpha.1` on `SayoMind/skalda` (`main` pushed + `Skalda.Setup-v0.5.1-alpha.1-win-x64.exe`, `Skalda-v0.5.1-alpha.1-win-x64.zip`, `SHA256SUMS.txt`, and `Skalda.Setup.exe`).

**0. Permanent project rules (`GEMINI.md`).** Created [GEMINI.md](GEMINI.md) at the repository root documenting the actual pinned stack (**.NET 10 LTS** `net10.0` / `net10.0-windows10.0.19041.0`, originally scoped for .NET 8+, + **Windows App SDK 2.7.0**, SQLite + FTS5, strictly no WebView2), pre/post-task doc workflow, permissive clean-room & zero-stub rules, UI/toolbar (`32`/`36 DIP` `ShellGrid`)/icon/theming/motion/12-language i18n standards, and the Release verification gate.

**1. The "glow" and active-tab shade parity (`ΔRGB <= 1`).** Found by screenshots of the running app (`AppSession.GrabRect`/`SampleRect` falls back to `PrintWindow(PW_RENDERFULLCONTENT)` when `CopyFromScreen` fails in restricted tokens, and `AppSession` filters explicitly for `Title == "Skalda"` to skip Windows 11 `UAC_InputIndicatorOverlayWnd`). Sources: WinUI's system focus visual (2 DIP white + 1 DIP black frame); the active tab's `TabViewSelectedItemBorderBrush` outline and semi-transparent `TabViewItemHeaderBackground` letting the dark title bar bleed through; late-loaded `SelectedBackgroundPath` (`x:Load="False"`) on inactive tabs missing the active-surface hook; `TabCoverStyles` enforcing `0.12` scrim on smooth `Color`/`Gradient` covers and non-zero bottom fade on active `ScrimBrush`; and `PageView`'s `PaperLayer` drawing texture over `CoverArea`/`PageTopBar` (`+2` RGB shift) while `TabPaper` disabled on covers. Fixed across `MainWindow.xaml`, `MainWindow.Surface.cs` (`_hookedSelectedPaths`, `SelectorItem.IsSelectedProperty`, `TabHighlightHeight = 2`), `Core/Theming/CoverTone.cs` (`textured` flag), `MainWindow.TabCover.cs` (bottom `ScrimBrush` fade to `0`), `PageView.xaml` + `PageView.xaml.cs` (`TopBarPaper` row-0 isolation and `Paper` inside `PaperClipHost` with rounded top Composition clip when covered), and `Helpers/Bind.cs` / `Helpers/ShellGrid.cs` (`PageSurface.ThemeBrush`, `ActualThemeChanged`, `RefreshTreePlates`). Both plain (Light/Dark, multi-tab), colored (`sky`), solid-cover (`color:#E03E3E`), and gradient-cover (`gradient:0`) tabs now match the upper page surface pixel-for-pixel (`ΔRGB <= 1`).

**2. Cover up to the tab.** `CoverArea` moved out of the page body to the top of the page (`Grid.RowSpan=2`, 252 DIP: the 52 DIP top
bar + 200), behind the top bar. One layout for page and tab (`Core/Theming/CoverGeometry`): pictures (uploads and patterns) are laid
out like CSS `cover` over the cover box extended upwards by the tab's height (`TabReach` 40), gradients are absolute-mapped over the
same box (`Helpers/CoverPaint`); the tab's layer and `SelectedBackgroundPath` take exactly the piece above the page (`MainWindow.TabCover.PlaceTabCover`, re-anchored on layout, strip scroll, `PageTabs_SelectionChanged`, and `PageView.CoverLayoutChanged`). The parallax is clamped (`Max(…, -limit)`) so the top bar never loses the cover behind it; the cover image sits in a `Canvas` (a larger-than-slot image was layout-clipped). Breadcrumbs and the actions sit on plates (`h:CardGrid`, corner 8): over a cover a dense scrim (`HeaderPlates`: page colour at 78 % dark / 86 % light, AA ≥ 4.5:1 for the weakest text over black, white and grey), otherwise the quiet sidebar plate.

**3. Square corner.** The sheet's corners are `0,8,8,8` for good (`SheetCorners`), and its composition clip is a `RectangleClip` with a
radius per corner (the old rounded-rectangle clip rounded the page under the first tab even when the border was square). The first tab
stays flush (`FlushTabStripStart`); `PageTabs` reports `sheetCorners=…` in its automation help text.

**4. Save button & Shell grid.** The text indicator left of Palette is gone; `SaveButton` sits between History and ⋯ on the right-hand grid
(Palette one column left of Undo, Comments under Undo, History under Redo, Save under Minimize, ⋯ under Maximize; `PageCommentsButton` uses `Toolbar.Kind="ShellPill"` so all five actions align cleanly to `36 DIP` `ShellGrid` height). New icons in `tools/make-icons.py` (1.5 px, 16 × 16): `save-check`, `save-sync` (pulsing on the composition thread while writing), `save-dot` (unsaved), `save-alert` (failed). Tooltip: "Saved at HH:mm" / "Saving…" / pending / failed + "Click to save now". A click calls `AutoSaveCoordinator.FlushAsync()` (writes now and ends in `Saved` when nothing is pending).

**5. Tab scroll pair.** WinUI's two scroll buttons (`ScrollDecreaseButton` / `ScrollIncreaseButton`) are collapsed and kept collapsed;
`TabScrollLeftButton` / `TabScrollRightButton` sit together before + (`MainWindow.TabScroll.cs`), shown only while the tab list's
`ScrollableWidth > 0` (fade in), enabled per side, part of the caption's pass-through regions only while shown.

**6. Rail.** 56 DIP; every plate is 44 DIP (36 + 2 × 3 padding + 2 × 1 stroke) and centred: `Sidebar.Padding` 6/6 in the rail (8/0
open), the sidebar button's new plate (`SidebarTogglePlate`) at 6 (8 open), the search magnifier 44 DIP wide and centred, the footer
plate centred. The sidebar clips to its own bounds.

**7. Cover buttons.** Icons only (32 × 32) on one plate in the cover's bottom-right: change (palette), upload (`image-upload`),
reposition (`arrows-vertical`, uploaded pictures only: a slider flyout), remove (trash). Hidden (opacity 0, not hit-testable) until the
pointer is over the cover, while a cover flyout is open or while the keyboard is on them; fades on `MotionTokens.RevealTransition`.

**8. Motion.** The start-up page entrance (fade + 8 DIP rise, decelerate, 160 ms) is the reference: `Core/Theming/MotionTokens`
(`WindowEntrance`, `OverlayTransition` 160 / 120 ms, scale 0.97, 6 DIP rise; `FlyoutTransition`; `RevealTransition`), exposed by
`AnimationConfigService` (`WindowEntranceAnimation`, `OverlayTransitionPreset`, `Durations(preset)`) and scaled by the one multiplier.
`Motion.Overlay` plays the preset on the scrim and the panel on the composition thread; `Motion.Prewarm` pre-layouts Settings / Trash / Search while idle (`1.2 s` after startup); `Motion.Pop` and hover fills follow the speed tokens; `Motion.CancelHide` / `Motion.ResetVisual` reset composition `Translation` cleanly, and `ResponsiveDatabaseToolbar.OpenSearch` skips animations when `IsEnabled == false`.

**9. Tests, build, and `./dist`.** 13 new strings in all 12 languages (`tools/strings/stage17-polish.json`). Release verification (`dotnet build Skalda.sln -c Release`): **0 errors, 0 warnings**; `Skalda.Core.Tests` **755/755**, `Skalda.ViewModels.Tests` **261/261**, `Skalda.Setup.Tests` **21/21**; UI polish/parity tests (`AlphaPolishUiTests` 5/5, `SidebarCollapsedAlignmentUiTests` 2/2, `TabCoverRenderingUiTests` 2/2, `WorkspaceCornerAndTabFlushUiTests` 3/3, `CoverHeaderContinuityUiTests` gradient & top-bar plates 2/2, `SidebarFooterCardUiTests` 3/3, `WorkspaceGeometrySymmetryUiTests` 3/3) all pass headless via UIA/`PrintWindow` (**20/20** non-`SendInput`; `LayoutOverlapUiTests` 5/5 and `TheCover_Runs...` hover step require interactive desktop `SendInput` unavailable in the sandboxed agent token); published `dist/Skalda` via `dotnet publish -c Release -o dist/Skalda`.
## Stage 16 — Covers on tabs, session restore, Markdown, footer plate (`v0.5.0-alpha.1`) ✅ (2026-11-25)

**Version.** The task named the release `v0.4.3-alpha.1` in its title and `v0.5.0-alpha.1` for the tag, the installer and the link;
asked, the owner chose **`0.5.0-alpha.1`** (above 0.4.0-alpha.1, 0.4.1-pre-alpha.6 and 0.4.2-pre-alpha.7 in SemVer 2.0).

**1. Cover on the tab** (`MainWindow.TabCover.cs`, `Core/Theming/CoverTone.cs`). A layer (`Grid`, not hit-testable) is inserted at the
bottom of each tab's `TabContainer`, under icon / title / ×, with negative margins equal to the container's padding (the first try sat
inside the padding and a pixel test caught it) and the container's corner radius: fill (`Bind.CoverBrush` for gradients / colours, an
own `ImageBrush` UniformToFill for patterns and pictures, moved by `Transform` from the cover offset and the picture's overflow), veil
(`TabCoverStyles.InactiveVeil` 0.30 / hover 0.18 in `VeilColor(theme)`, 0 on the active tab) and scrim (vertical gradient, full
strength over the text band). `CoverToneAnalyzer`: tone of `gradient:` / `color:` / `pattern:` values (patterns rendered at 320×80
once), pictures decoded by the UI to ≤ 128 px (`BitmapDecoder`) and measured once per SHA-256 (mean, 10th / 90th percentile, the band
always contains the mean). `TabCoverStyles.Compute` picks white or #1B1B1B by contrast with the veiled mean, then the smallest scrim
(≥ 0.12 on textured covers) that lifts the contrast against the worst percentile to 4.5:1, compositing in sRGB like the compositor.
Text colour: per-tab foreground resources + a theme flip (visual states re-read them; without it the selected title stayed light —
seen on a screenshot) + direct `Foreground` on the header texts and the close button. Paper over the active tab is off while it has a
cover. Hooks: `Cover` / `CoverImagePath` / `CoverOffset` changes, selection (`ApplySheetColour` → `RefreshTabCovers`), pointer
enter / exit. The tab's automation help text says `cover=…;state=…;contrast=…;text=…` (tests and screen readers).

**2. Session restore** (`Core/Session/SessionState.cs`, `MainViewModel` "session" region, `PageTabViewModel` view state, `PageView`
scroll restore, `MainWindow` geometry). `session.json` lives next to the person's `settings.json` (so `UserVaultResolver`'s per-user
folders isolate it); `SessionStateStore.Save` writes a temp file with `WriteThrough` + `Flush(true)` and renames it. `Debouncer`
(600 ms, on the auto-save scheduler) is asked on tab open / close / select, scroll, caret block, database view, tree expand, sidebar
width / collapse and window move / resize; `Dispose`, user switch, vault switch and `UseSettingsStore` flush it. Restore (when
`AppSettings.RestoreSession`, default true): tabs in order (missing / trashed pages skipped), active tab, `PendingScroll` /
`PendingFocusBlockId` per tab; a vault without a session falls back to the old `settings.json` tab list. `PageView` applies the scroll
once `ScrollableHeight` reaches it (waiting through `LayoutUpdated`, stepping to the end of the current extent every 6 passes so the
virtualized list realizes more blocks, at most 240 passes), ignores scroll reports meanwhile, then puts the caret back (active tab
only). `DatabaseViewModel` starts on `SavedDatabaseView(owner ?? database)` and reports view switches. Window: `AppWindow.Changed`
reports the normal bounds (maximized keeps the last normal bounds); start: `WindowGeometry.FitInto(DisplayArea.FindAll())` (title
bar must be reachable on some monitor, else centred on the primary; shrunk to fit), `Maximize()` after the root is loaded. Settings →
General: `RestoreSessionSwitch`.

**3. Markdown** (`Core/Markdown/`). `NotionMarkdown` gained GitHub / Obsidian callouts (`> [!TYPE] title` + body → icon by type, an
emoji after the marker overrides), `<details>` / `<summary>` (nested, `## ` summary → toggle heading), `![[file]]` embeds (picture /
file / link-to-page), `[[Title|label]]` wiki links (via the new default `IImportLinks.PageByTitle`), `&nbsp;` empty paragraphs,
`<path>` and `"title"` in link targets, one-dash GFM table separators. `Frontmatter` reads the simple YAML these tools write.
`MarkdownImportService`: files, folders (recursive; `.obsidian`, `.git` etc. skipped; folder notes `X.md` beside `X/`, `X/X.md`,
`index.md`, `README.md`; a top-level `X.md` takes its sibling `X/`), titles from front matter > first `# ` > file name, tags in the page
block's props, cover from front matter, aliases for wiki links, pictures by relative path or by name anywhere under the import root,
lone links to the page's own notes place them (others become link-to-page blocks); one `Editor.Group`. `MarkdownExportService`: clean
names (`SafeFileName`), `X.md` + `X/` for subpages, `assets/` once per hash, link-to-page as `![[path|Title]]` (tells it apart from the
line that places a subpage), toggles `<details>`, callouts `> [!KIND]` (an icon without a kind: `> [!NOTE] 🔥`), databases as a GFM
table + card files with properties in front matter, `textOnly` single files. UI: `+`/`▾` menu, page ⋯, tree menu (page / section /
import here), Settings → Storage (files, folder, whole workspace), Explorer drag and drop on the sidebar and work area (the page
editor's own drop sends .md / folders to the import and attaches other files), `IDialogService.PickFilesAsync` (multi-select).

**4. Footer plate** (`Helpers/CardGrid` — a `Grid` with an automation peer, `FooterCard` in `MainWindow.xaml`). Same theme brushes as
`Bind.GroupBrush/GroupStroke` (`CardBackgroundFillColorDefaultBrush`, `CardStrokeColorDefaultBrush`), corner 8, stroke 1, padding 4.
Open: stretches with the panel (right margin 4 like the search field); rail: 46 DIP column (`RailWidth` 52 → 54). `Motion.SpringSize`
morphs Width / Height on the spring (dependent key frames sampled like `SpringFrom`) next to the buttons' glide, then clears to the
resting layout. Row / column spacing switches with the shape (empty rows added 12 DIP). The tree got `Margin="-4,0,0,0"`: its plates
were 4 DIP right of the search field (found by the new test).

**5. Tests and build.** Flaky settings tests: the three that failed once in the 0.4.0 run (and the appearance tests sharing the steps)
use `SettingsHub` (selection pattern for categories, `ValuePattern.SetValue` for the language query, stable-list and stable-bounds
waits) and `AppSession.WaitUntilStable` (same snapshot 3× at 100 ms) instead of clicks on elements that may still move; the subset
passed three runs in a row. New: Core `MarkdownRoundTripTests` (11), `TabCoverRenderingTests` (38); ViewModels `SessionRestoreTests`
(8); UI `SidebarFooterCardUiTests` (2), `TabCoverRenderingUiTests` (1 + an opt-in screenshot probe), `SessionRestoreUiTests` (1);
updated footer / rail geometry tests. Totals are in the release notes of the run below.

**Not done / to watch.** Horizontal scroll inside wide tables is not part of the session (the page scroller's horizontal offset is
stored, tables keep their own). The cover tone of a picture is cached per run (memory, by SHA-256), not on disk. Underline is still not
written to Markdown (no standard syntax). Importing a database exported as Markdown gives a page with a table and card subpages, not
a database (use the Skalda backup format for a lossless round trip).

## Stage 15 — Alpha polish, page links, springs (`v0.4.0-alpha.1`) ✅ (2026-11-25)

**1. Active tab colour and flush edge.** Cause of the "different shade": WinUI's TabViewItem template sets `TabContainer.Background`
to `TabViewItemHeaderBackground` (the *inactive* tint, 12 % white in dark / 35 % in light) in the Selected, PointerOverSelected and
PressedSelected states, drawn over the selected fill. Each tab now gets `TabViewItemHeaderBackground = Transparent` in its own
resources and the inactive tint as its own `Background` (only the Normal state shows it); a property callback keeps the selected
container transparent. One brush instance, `PageSurface.Active` (`ActivePageSurfaceBrush`), paints the selected tab path, the sheet,
the PageView root, the cover sheet surface and the empty state; with the paper effect on, a second `PaperLayer` over the active tab
continues the page's tile grid (`PaperLayer.SetPhase`). First tab: the template leaves 6 DIP before it (a 2 DIP min-width column and a
4 DIP list header); changing those template parts crashed the strip (COMException), so the tab list is shifted by the measured offset
(`FlushTabStripStart`). The first tab's selected container margin is `0,0,-1,1` (its left rim is the sheet's rim), the fill's
outward bottom-left curve is clipped, and the sheet's corners are `0,8,8,8` while the first tab is active, `8,8,8,8` otherwise
(bottom-right kept at 8: the task text listed `…,0,8`, which would cut one bottom corner of the floating sheet).

**2. Right-hand grid** (`Helpers/ShellGrid`): one column = one caption button (`RightInset / 3`, 46 DIP at 100 %). Undo / Redo sit in
the two columns before Minimize; the page actions use `ShellGrid.RightPadding` so Palette / Comments / History / ⋯ are under Undo /
Redo / Minimize / Maximize. With a side panel open the bar falls back to 8 DIP padding.

**3. Breadcrumbs** show ancestors only (`PageTabViewModel.HasBreadcrumbs`); root pages show none.

**4. Sidebar footer**: avatar + Templates + Trash + Settings, four 36×36 `Shell` buttons, one row starting on the sidebar button's X
(search field too: margin 0); a column on the same X in the rail, gliding on springs with an 18 ms stagger. The status text is in the
account switcher (`SwitcherStatus`, new `sw.statusNone`); the avatar's automation name / tooltip is `Identity.StatusText`.

**5. Header actions** (`HeaderActions`) are transparent and not hit-testable until the pointer is over `PageHeader` or a button gets
keyboard focus; `Motion.FadeTo` with a 4 DIP spring rise.

**6.** `shell.pages` = "Workspace" / "Рабочее пространство" (+ `welcome.todo1`) in 12 languages.

**7. Page links** (`Core/Model/PageLinks`): `skalda://page/<id>`, `BlockTypes.LinkToPage` (props `{"page": id}`) indexed into `links`
with mentions (one backlink per source page). Editor: `[[` and `@` open the page picker (`InlinePickerViewModel.Trigger`; `[[` lists
pages only); mention text = icon + current title, refreshed on every refresh (`LiveMentions`), so renames / new icons update all
chips; `/link` → `InsertLinkToPageAsync` (page chooser with a filter box); pasting a `skalda://page` link inserts a mention;
`OpenPageLink(id, newTab)` — plain click = `MainViewModel.NavigateCurrentTab` (replaces the current tab, or selects the target's
existing tab), Ctrl/middle click = new tab. View: `BlockView` hit-tests the RichEdit link under the pointer
(`GetRangeFromPoint`) on press/release. Backlinks: `PageTabViewModel.Backlinks` under the title. Copy link: tree context menu and the
page ⋯ menu. Tests: `Skalda.Core.Tests/Search/PageLinksTests`, `Skalda.ViewModels.Tests/PageLinksTests`.

**8. Heading spacing**: `PageMeta.HeadingSpacing` (schema v4 column `heading_spacing`), `HeadingSpacing.Gap` (24/18/12 standard,
12/8/6 compact, 32/24/16 spacious), `BlockViewModel.HeadingGap` (0 for the first block of a list) bound to the block's top margin;
page ⋯ menu → "Space before headings".

**9. Code header**: icon-only Copy (check for 1.5 s) and Run (split; the preview kind shows the external icon); names / tooltips via
`Loc`. Buttons stay 32 DIP (the app-wide minimum click target enforced by `UiHygieneTests`) instead of 28–30.

**10. Motion** (`Helpers/Motion`): springs with damping 0.8 and ω = 2π / 0.25 s (settles ≈ 265 ms at 1×, scaled by the speed, instant
at 0×). Interactive moves use key frames sampled from the spring on XAML `TranslateTransform` / `ScaleTransform` (hit area follows);
decorative ones use `SpringVector3NaturalMotionAnimation`. New: tab grow / shrink, overlay fade + pop (settings, search, trash), sheet
glide on sidebar toggle, footer row ↔ column, tree `AddDeleteThemeTransition` + `RepositionThemeTransition`, toggle fade-close, code
output enter / fade, gutter fade, backlinks rise.

**11. Tests and build.** New: `AlphaPolishUiTests` (pixel check that the active tab and the page have the same colour in Dark and
Light, first tab flush, square corner, right grid, footer line), `PageLinksTests` ×2; updated tests for the new footer, breadcrumbs,
icon-only Copy, "Workspace", plus `PageLinksUiTests` (typing [[, Enter, clicking the chip opens the page, Backlinks: 1). Release
build: 0 warnings, 0 errors. Tests (Release): Core 695, ViewModels 249, Setup 21, UI 116 — 1,081, all green. In the first full UI
run three Settings tests failed once on timing and passed in every re-run (the material test was already known as timing-sensitive
in the long run); the layout audit caught the footer buttons mid-glide in the compact layout, so the floating sidebar no longer
glides its footer (the whole panel slides in).

**Not done / to watch.** "Align the icons of the other panels to the same grid" was applied to the title strip and the page bar
only; side panels (comments / history) keep their own padding. The sheet's bottom-right corner stays rounded (see 1). The version
`0.4.0-alpha.1` sorts *below* the published `0.4.1-pre-alpha.6` in SemVer; the installer does not compare versions, but a future
auto-updater would need to know. Vault schema v4: older builds refuse to open a vault once this build has opened it.

## Stage 14 — One title strip, seamless tab, rail sidebar, runnable code blocks, one icon set (`v0.4.2-pre-alpha.7`) ✅ (2026-11-24)

**1. Pointer acting above the drawn cursor.** Diagnosis: `PointerHitTestAccuracyUiTests` hover-measures each control (picture
before and after hovering the middle of its UI Automation rectangle, the area XAML hit-tests) and clicks it. On this PC (3440×1440,
100 %) the title strip, sidebar, tabs, checkboxes and page bar were within 1 px in a normal and a maximized window, before and after
scrolling, so the offset was not reproducible as a steady state here. The code had one class of defect that produces exactly that
symptom: composition-only transforms on interactive elements. `Motion.Enter` animated the visual's `Translation` of the page
`ScrollViewer`, child block lists, settings pages and the sidebar; tree rows had implicit composition `Offset` animations; the sheet
had `Translation.Z = 24`. XAML does not know a composition translation and keeps hit-testing at the layout position, so pixels and
click areas drift apart while an entrance runs, and stay apart when one is interrupted (tab switches unload/reload the page mid-way).
Fix: every interactive move is a XAML translation (`UIElement.Translation` + `Vector3Transition`, `Motion.TranslateFrom` /
`SlideInX`), only opacity stays on the composition thread, tree rows no longer animate their offset, the sheet has no Z translation
(its elevation is now a composition shadow behind it). The title-bar pass-through rectangles are physical pixels
(`TransformToVisual` × `RasterizationScale`, including the 8K/16K root zoom).

**2. One title strip (48 DIP, `TitleBarHeightOption.Tall`).** Sidebar button over the sidebar; tabs, +, drag area, Undo / Redo and
the caption buttons on one line (`TabStripFooter`). Logo, "Skalda" and the vault name removed. `MainWindow.TitleBar.cs`:
`SetTitleBar(AppTitleBar)` for the whole strip, `InputNonClientPointerSource` pass-through for the controls, room for the caption
buttons from `AppWindow.TitleBar.RightInset`.

**3. Seamless tab, no dividers, elevation.** `TabViewBorderBrush`/`TabViewItemSeparator` transparent; the sheet rim is 1 DIP on
the sides and bottom only (`SkaldaSheetRimBrush`, white 7 % dark / black 9 % light) and the active tab uses the same rim. Inactive
tabs: `ChromeSeparation` keeps ≥ 5 % OKLCH ΔL from the page (pure black / pure white pages included). Layered shadow
(`MainWindow.Surface.cs`): ambient halo + key shadow (dark 0.30/0.58, blur 36/32, Y 0/6; light 0.08/0.17).

**4–6. Sidebar.** No divider; an invisible 8 DIP resize band (`SplitterGrid`, now with an automation peer) is the gap along the
sheet. Search moved to the sidebar top. Closed sidebar = 52 DIP rail (`MainWindow.Sidebar.cs`); Templates / Trash / Settings are
36×36 icon buttons (tooltip + automation name) that glide row ↔ column with XAML translation transitions. The SQLite status moved to
Settings → Storage & Backups with *Open database folder* (checks the folder exists, never creates it).

**7. Icons.** One generated set (`tools/make-icons.py` → `IconData.g.cs`, 77 outline icons, 16 DIP grid, 1.5 DIP line); XAML uses
the attached property `h:Icons.Name`. (An x:Bind function call such as `{x:Bind h:Bind.Icon('plus')}` is evaluated once and its
geometry is shared by every PathIcon with the same call — one geometry can only have one parent, which crashed the start.)

**8. Row hover** (`BlockView`): `HoverPlate` (radius 6, `SkaldaBlockHoverBrush` ≈ 3.5 %) behind the block's own row only, fading
with `AnimationConfigService` (110 ms). A RichEditBox / TextBox consumes the pointer inside its text area, so the row listens on the text controls too (`HookTextPointer`); before that, neither the tint nor the + / drag gutter appeared while the pointer was over the words.

**9. Code blocks.** Header: language, Copy (check mark for 1.5 s), Run (split: Run here / Run in terminal); 32 DIP high (the
app-wide minimum click target, `UiHygieneTests`). Engine: `Skalda.Core.CodeExecution` (`RunnableLanguages`, `CodeRunner`,
`RunConsent`, `ToolLocator`), scripts in `%TEMP%\Skalda\Runs` (cleaned after 2 days). UI: `BlockView.Code.cs`, `CodeOutputPanel`.

**10. Geometry.** `Themes/SkaldaSpacing.xaml` tokens; `WorkspaceGeometrySymmetryUiTests` checks one strip line and centre band,
8/8/8 DIP gaps, the 52 DIP rail and the row ↔ column footer in the running app.

**11. Localization, tests, build.** 27 new keys in all 12 languages (`LocalizationCompletenessTests`; "{0} ms" and Italian
"Output" are identical by design). Build: 0 warnings, 0 errors. Tests: Core 680, ViewModels 238, Setup 21, UI 110 (1,049; `CodeBlockUiTests` added after the last full run: Copy, Run here with PowerShell, row hover). In the last full UI run 105/107 passed; the two others (`AppearanceFlowTests.The_material_can_be_changed_and_is_saved`, the maximized case of the hover test) pass when run alone: the material test is timing-sensitive in the 15-minute run, and the hover test was fixed to skip disabled controls (a third-party FPS overlay prints changing numbers over the disabled Redo button in a maximized window). Release build in `dist/Skalda` (0.4.2-pre-alpha.7); zip/installer were not rebuilt (`scripts/release-milestone.ps1` also publishes to GitHub).

**Not done / to watch.** The persistent offset could not be reproduced on this PC (see 1): if it still happens, note the display
scale, window state and where on screen, and run `PointerHitTestAccuracyUiTests` there. During this stage the desktop stopped
presenting WinUI content for a while (every Skalda build, also the old release, drew black) — a machine/session state, not the app.

## Stage 13 — Visual polish: floating work area, cover layering, paper, page colours, no-transparency mode ✅ (2026-11-24)

1. **Floating work area** (`MainWindow.Surface`): the tab view's content presenter is a raised sheet — 8 DIP corners like the
   Windows 11 window, a 1 DIP card stroke, a `ThemeShadow` (translation Z 24) cast on a receiver behind it, a rounded
   composition clip for the page, and 6 DIPs of room on the right and bottom so corners and shadow are visible. The selected
   tab uses the page colour and joins the sheet; the empty state uses the same card.
2. **Cover under the sheet** (`PageView`): the top bar is fixed; the cover is the bottom layer of the page body and drifts up
   at 0.35× the scroll speed (an `ExpressionAnimation` on the composition thread reading the scroll viewer's manipulation
   property set; 0× when animations are off); the content sheet (title, text, tables, databases) scrolls at full speed with
   12 DIP rounded top corners, a soft upward shadow onto the cover and a 24 DIP overlap, so it slides over the cover and hides
   it. The page emoji straddles the edge and scrolls away with the page. The body is clipped, so the drifting cover never
   draws over the top bar (found on a screenshot).
3. **Paper texture** (`Skalda.Core/Theming/PaperTexture`, `Views/PaperLayer`): a seamless 256×256 tile generated at start
   (fine periodic pulp, blurred micro-grain, a few hundred wrap-around fibres; no image files), painted as dark ink at 3 %
   (light theme) or light ink at 2 % (dark theme) by a grid of images sharing one bitmap; never hit-testable. Settings →
   Appearance → "Paper effect on the page" (on by default, per person, instant). A first version had visible blotches on
   white pages; the pulp was made finer and weaker and the grain blurred.
4. **Page colours** (`PageColors`, schema **v3** `pages.background`, `PageMeta.Background`): eleven presets (warm paper, sand,
   peach, dusty rose, lavender, sky, ocean, mint, sage, lemon, graphite) or any `#RRGGBB`, adapted in OKLCH — a pastel of
   the hue in the light theme, a deep muted tone in the dark theme — with text at ≥ 7:1 and secondary text at ≥ 4.5:1.
   `PageTabViewModel.Background/Palette/SetBackground` (one undo step, saved with the page); `MainViewModel.IsDarkTheme` makes
   palettes follow the theme. UI: a palette button in the page top bar and "Page background…" in the page menu open
   `Views/PageColorPicker` (swatches as they will look, a compact `ColorPicker` with HEX, reset). Tabs: inactive tabs get a
   soft tint of their page (stronger on hover), the selected one the page colour, plus a 3 DIP accent strip; the brushes go
   into each tab's resources and a theme flip makes the template's visual states re-read them.
5. **One plate per expanded branch** (`SidebarViewModel.UpdateGroups`, `TreeGroupPosition`): an expanded top-level page or
   board and every visible descendant share one rounded (8 DIP) card-coloured plate with a 1 DIP stroke — top row, middle
   rows, last row; deeper levels join the same plate (no boxes in boxes); rows touch (presenter margin 4,0). Collapsing
   removes it.
6. **Sidebar button**: an outline window-with-side-panel `PathIcon` (filled panel while the sidebar is open, outlined when it
   is closed), with "Hide the sidebar" / "Show the sidebar" tips.
7. **Bigger drag handles** (`Helpers/GripButton`): 28×30 DIP grab area, six 16 DIP grip dots, the move cursor, a 6 DIP rounded
   hover fill; the block gutter column grew to 60 DIPs (24 + 28 + 8) and the table handle column to 36 DIPs, so nothing
   overlaps the check box (checked by UI tests).
8. **"Turn off transparency completely"** (`AppearanceSettings.DisableTransparency`, main appearance block): no system backdrop
   (`SystemBackdrop = null`), solid window, sidebar, settings menu, search and trash panels, menus and flyouts (the popup
   brushes, the account switcher now follows them), opaque tab tints; theme and gradient keep working as solid colours.
   In Experimental the material, tint, luminosity and translucency controls are disabled with an explanation.

**Tests**: Core — `PageColorTests` (36: contrast and lightness bands for every preset and odd colours, hue kept, storage,
undo, schema v3), `PaperTextureTests` (seamless, soft, deterministic); ViewModels — `VisualPolishTests` (tab palette in both
themes, undo, restart; transparency switch disables the material controls; paper switch; branch plate positions);
UI — `VisualPolishUiTests` (cover visible then covered after scrolling, read from pixels, and the emoji scrolls away; the
colour picker sets and resets; the handle is ≥ 28×30 DIPs with a gap before the check box; the transparency switch is
saved and disables the Experimental controls; an expanded board's rows touch). All new strings in 12 languages.

## Stage 12 — UI polish without overlaps, per-user vaults, profile, autosave, animations, translations ✅ (2026-11-24)

### Phase 2 — account switcher, a vault per person, directory data, profile editor ✅
- **Account switcher** (`Views/AccountSwitcher`): the sidebar card opens a Windows 11 Start-menu style flyout (acrylic,
  8 DIP corners, pop-in): 48 DIP avatar, name, `CORP\alice · alice@example.local`, job title · department, **Edit profile** and
  **Sign out**; the other profiles one click away (a PIN is asked in a password box); **Create profile**, **Sign in to
  domain** (the Windows account when the PC is joined, else the form in Settings) and a gear for Settings → Accounts.
- **A vault per person** (`Skalda.Core/Storage/ProfileVaultRouter`, `Skalda.ViewModels/UserVaults`): `Users\local_<id>\Default`,
  `Users\CORP_alice\Default` (sanitized `DOMAIN_user`, no path tricks), `Users\guest\Default`, each with its own SQLite
  database and assets, and its own settings file `settings\users\<folder>\settings.json` (open tabs, language, theme,
  materials, recent emoji), started as a copy of the shared one. `vaults.json` keeps the bindings. **Migration**: the vault
  used before (Documents\Skalda\Default or the last vault opened) is adopted by the first person who signs in, so no data is
  lost; a folder opened by hand (Settings → Storage) is remembered for that person. **Switching**: `IdentityViewModel`
  notices that the signed-in person changed → `MainViewModel.UserSwitchRequested` (auto-save flushed, settings saved) →
  the app opens that person's vault in a new window and closes the old one (its view model writes everything and closes
  SQLite with `wal_checkpoint(TRUNCATE)`); a new vault is seeded in that person's language. When two people share a vault
  (the first adoption) only the settings file changes and the window stays.
- **Directory data** (`WindowsDomainProvider`): displayName/cn, mail, title, department, company, telephoneNumber, mobile,
  physicalDeliveryOfficeName and thumbnailPhoto/jpegPhoto through `UserPrincipal.GetUnderlyingObject()` (Samba AD and AD use
  the same names); `Lookup(account)` refreshes a known account. **Groups**: `GroupClassifier` keeps only real directory
  groups (the SID decides: only `S-1-5-21-…`; names of English and Russian Windows: NT AUTHORITY, BUILTIN, Everyone/Все,
  CONSOLE LOGON/КОНСОЛЬНЫЙ ВХОД, LOCAL/ЛОКАЛЬНЫЕ, integrity labels, claims, local groups of this PC); the tokens are kept
  apart (`SystemGroups`) and shown under "Show Windows system tokens". Profiles saved by older versions are cleaned on load.
  **Cache**: the answer is stored in the profile (`DirectorySnapshot`, `avatars/<id>/directory.jpg`); a domain profile opens
  at once from the cache, the Windows sign-in of a known account switches immediately, and the directory is asked again in
  the background (worker thread, 20 s limit; an unreachable controller keeps the cached card and says why). The directory
  photo becomes the default avatar until the person picks one. Profile writes are serialized (a background refresh and an
  explicit one raced on profiles.json; found by a test).
- **Profile editor** (`ProfileEditorViewModel`, `Views/ProfileEditorView`): avatar from **every Unicode emoji**, an
  **uploaded photo** (PNG/JPG/WebP/BMP) with a round crop dialog (drag, 1–4× zoom slider and mouse wheel; `PhotoCropMath`),
  saved as 256×256 and 64×64 PNG with its SHA-256, reset to the emoji or to the directory photo; card fields (full, first and
  last name, display name, status/about, job title, department, organization, e-mail, work and personal phone, messenger,
  website; directory values show as placeholders and local values win); for a domain user the block "Data from the domain"
  with **Update from domain**, login, UPN, title, department, mail, phones, office, SID and the groups. No Save button: the
  fields are written by the auto-save coordinator. Opens from the switcher and from Settings → Accounts.
- **Emoji library** (`Skalda.Core/Content/Emoji/EmojiCatalog`, data built by `tools/build-emoji.py` from the official Unicode
  `emoji-test.txt` and CLDR annotations, ~500 KB gzip): 1,898 emoji (RGI up to Emoji 15.1, what the Windows 11 font shows) in
  nine categories, 315 with five skin tones, names and keywords in all 12 languages; search matches the interface language
  and English. `Views/EmojiPicker`: search, categories + Recent (per person), skin tone, localized names as tooltips and
  automation names. Used for profile avatars, page icons and callouts.

### Phase 3 — Notion-like auto-save, GPU animations with a speed setting ✅
- **`AutoSaveCoordinator`** (`Skalda.Core/Saving`): sources register "has pending" + flush; `MarkDirty` writes 350 ms after the
  last change and never later than 2 s after the first unsaved one (continuous typing is written too); `FlushNow` on tab
  switch, page switch, user switch, window deactivated or minimized, window closed and `ProcessExit`. Sources: the typing
  buffer of every page editor, a page title being typed (saved without trimming the text box), the profile card. Immediate
  commits (cells, drag and drop, covers, icons) are reported as saved. The 400 ms timer of the editor view is gone.
- **Save indicator**: "Saving…" → "Saved" in the page top bar, fading out after 1.5 s; fixed width, only the opacity changes,
  so the bar never shifts; "Not saved: see the log" on failure.
- **`AnimationConfigService`** (`AnimationSpeedMultiplier` = 0 / 0.5 / 1 / 1.5 / 2; 0 when Skalda or Windows "Animation
  effects" turns animations off) and **`Motion`** (composition animations off the UI thread, Fluent decelerate curve,
  120–180 ms bases): the database view pill glides to the new view (its last position is remembered per database); pages,
  tabs and settings categories enter with a fade and a 6–8 DIP rise; the account switcher, cover picker, emoji picker, slash
  menu, settings window and every dialog pop in (0.96 → 1 + fade); tree items glide when the tree changes (implicit offset);
  toggles open with an entrance; the sidebar slides in; the database search grows from the magnifier; toolbar buttons fade
  their hover and press fill (the WinUI brush transition, scaled).
- **Settings → Appearance → Experimental → Animations**: on/off, a five-step speed slider with its name, and a live preview
  (a pill sliding between three labels at the chosen speed; "Preview" replays it). "Reset appearance" resets it.

### Phase 4 — 12 languages complete, checks ✅
- **Final run (2026-11-24)**: `dotnet build -c Release` 0 errors, 0 warnings. Core 582, ViewModels 234, Setup 21, UI 94 — all
  green (the language-cycle UI test now reads the expected texts from each language dictionary, since none is English any more).
  Not verified: a live Samba / Windows domain controller (attributes, photo and groups are covered with a scripted provider).
- **Translations**: the ~330 strings of stages 9–12 that were still English in ten languages (themes, identity and domain,
  comments, history, diagnostics, sample data, templates, example pages, covers, inline databases, the database toolbar, the
  sidebar card) and every new string of this stage (account switcher, profile editor, directory fields, emoji categories and
  skin tones, auto-save, animation speeds) are translated into all 12 languages (`tools/strings/translate-*.json`,
  `stage12-phase2.json`; `tools/add-strings.py` takes rows of 10 or 12 languages).
- **`LocalizationCompletenessTests`**: no non-English dictionary may keep an English phrase (a text identical to en-US),
  except international terms (Skalda, OK, SQLite, SID, PIN, Email, URL, Windows…), acronyms, texts without letters and the
  reviewed `identical-by-design.json` (words that are the same in that language such as German "Status", French "Date",
  Italian "Password", formula keywords, a sample host name); stale entries fail too; placeholders must match.
  `tools/untranslated.py` applies the same rule, `tools/missing-strings.py` lists keys used in code but missing in the dictionaries.
- **Tests added**: Core — `AutoSaveCoordinatorTests` (5), `EmojiCatalogTests` (11), `DirectoryProfileTests` (6), localization
  completeness (34); ViewModels — `UserVaultIsolationTests` (7: A's edits are physically absent from B's database, WAL,
  full-text index and assets; adoption of the existing vault; folders opened by hand; per-person settings; switch events;
  seeding), `AutoSaveTests` (5: debounce, tab switch, title, close + restart, crash simulated with a second connection),
  `ProfileEditorTests` (7); UI — `AccountSwitcherUiTests` (2: switching people through the flyout, each window shows only its
  own vault; editor autosave and emoji search); `LayoutOverlapUiTests` now covers 1920/1600/1280/1100/1024/960/860/760/720/680/560/480.

### Phase 1 — geometry: no overlaps, one 32 DIP height, adaptive database toolbar, text that fits ✅
- **Adaptive database header** (`Views/Database/ResponsiveDatabaseToolbar`, rules in `Skalda.ViewModels/Layout/DatabaseToolbarLayout`):
  view tabs, `+`, search, Filter / Sort / Group / Properties and New in one row. The cascade as the width drops:
  (1) the search box (200 DIPs) folds into a 32×32 magnifier that grows back into the field on click (160 ms animation) and
  folds again when it loses focus empty; (2) the tools lose their labels (icon + tooltip, an accent dot when filter / sort /
  group is active); (3) the view tabs that do not fit move into a `+N ▾` menu right after the last tab that fits — the
  selected view always stays visible; (4) the tools fold into one `…` menu; (5) in a very narrow place (an inline database
  in a column) the tools take a second line under the tabs. Nothing scrolls, nothing is cut off. The forms are chosen in
  `MeasureOverride` from the width actually offered (an element wider than its slot is arranged at its own width and
  clipped, so `ActualWidth` never reports the shortage — this was why the old toolbar ran under the view tabs). Every control
  gets an explicit width computed from its text, so the arithmetic and the real layout agree.
- **One height and one look** (`Helpers/Toolbar`, `h:Toolbar.Kind="Subtle|Accent|Field"`): every toolbar control is exactly
  32 DIPs (`Height`/`MinHeight`/`MaxHeight`, centred), flat at rest, a soft 6 DIP rounded fill on hover; New keeps the accent
  fill at the same height and radius. Applied to the database header, the title bar (sidebar toggle, search, undo, redo),
  the sidebar "Pages" buttons, the tab strip `+`, the page top bar (breadcrumbs, comments, history, `…`), Add icon / Add cover,
  the cover buttons and the trash panel.
- **No overlaps in the block row**: the gutter `+`/`⋮⋮` buttons were 20 DIPs wide in XAML but the app-wide 32 DIP minimum made
  them 64 DIPs in a 44 DIP column, so they ran over the to-do box. Now the gutter column is 52 DIPs (two 22 DIP buttons with
  the minimum switched off + an 8 DIP gap), and the content column starts after it. The table of a database has two fixed
  lead columns of its own: a `⋮⋮` drag handle (drag onto another row to move it; click for the row menu) and a row selection
  box (select all in the header; "N selected · Delete · Clear selection" bar).
- **Text that does not fit**: the sidebar splitter (210–420 DIPs, default 270, saved; accent line on hover; double-click
  restores the default); `h:TextTrimmingToolTip.IsEnabled` shows the full text in a tooltip **only** when a text is really
  cut off (sidebar tree and favorites, footer, search results, trash, database cells and headers, profile card); the
  profile is a fixed 52 DIP two-line card — 32 DIP round avatar with a domain/local badge, the display name (bold, one line),
  the short id (`CORP\alice` or "Local profile", one line); page tabs are 120–220 DIPs with an ellipsis and the full title in a tooltip.
- Also fixed: the "Load more" glyph in database lists was mojibake (UTF-8 read as CP1251).
- **Layout audit** (`--audit-out`) now audits the block gutter as if hovered and exempts only the pointer-only gutter and row
  handles from the 32×32 target rule (their commands are on the keyboard and in context menus).
- **Tests**: `DatabaseToolbarLayoutTests` (14: every level, selected view kept, fits at every width 190–1400, levels grow
  monotonically, read-only), `IdentityViewModelTests.SidebarCard_…`, UI `LayoutOverlapUiTests` (6: header at 9 window widths —
  no overlap, 32 DIPs high, one centre line, every view reachable; magnifier open/fold; `+N` menu brings a view back;
  inline database in a ⅓ column wraps and stays inside the column; to-do box vs gutter; sidebar footer and the two-line card).
- **Found by the audit once the hovered gutter was included**: on Compact/Standard widths the page padding (16/48 DIPs) is
  narrower than the gutter, so `+` hung outside the window — the editor now reaches into the padding only as far as the
  padding goes (`Bind.EditorMargin`); breadcrumbs (max 240 DIPs) used a StackPanel, so long titles ran out of the button
  instead of ending in an ellipsis — now a Grid with a star column.
- Build: 0 errors, 0 warnings. Core 521, ViewModels 215, Setup 21 green. UI 92: the full run passed everything except the
  27 audit cases hit by the two findings above; after the fixes the audit matrix, layout and editor tests (46) all pass.

## Stage 11 — Audit: crashes, themes, layout, databases, demo content ✅ (2026-11-24, `v0.3.1-pre-alpha.4`, built locally, not published)

### Phase 1 — logging, crashes, dead buttons ✅
- **Log** (`Skalda.Core/Diagnostics/Log`): `skalda-YYYY-MM-DD.log` next to `settings.json` (`%LOCALAPPDATA%\Skalda\logs`, or `<--settings-dir>\logs`),
  Info/Warning/Error/Fatal, errors carry version, OS, runtime, language, theme, backdrop and the full exception; rolls over at 10 MB
  (`.1.log`…), keeps 14 days, never throws. `App` hooks `Application.UnhandledException` (logs, keeps running and shows the error
  bar; more than 10 errors a minute ends the process), `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`.
  Settings ▸ About: *Open logs folder*, *Copy last error*. `CrashLog` is gone. Test runs log into `%TEMP%` (module initializers).
- **Language switch crash (RU → EN → DE)** — root cause from the crash log: `AccountsPanel` rebuilt itself on `LanguageChanged` but
  re-added its long-lived `_current`/`_profiles`/`_message` elements to new sections while they still had their old parent →
  `COMException 0x800F1000` thrown inside `LocalizationService.SetLanguage` from the click handler; the first switch left the UI half
  translated, the second ended the process. Fixed: the page is rebuilt from new elements; listeners subscribe on `Loaded` and
  unsubscribe on `Unloaded` (`AccountsPanel`, `ColorWheelView` — both leaked into closed windows after a vault switch);
  `LocalizationService` now calls every listener separately and logs a failing one instead of aborting the switch.
- **Settings menu stayed in the old language:** `SettingsCategory` was a record bound `OneTime`; it is now observable and bound `OneWay`.
  The TabView close button (a WinUI resource in the Windows language) gets its name/tooltip from the dictionary;
  `ApplicationLanguages.PrimaryLanguageOverride` follows the app language for built-in WinUI texts.
- **Domain sign-in crash:** `ValidateCredentials` throws `LdapException` (not caught), and the service raised `Changed` on the worker
  thread, so the bound profile list changed off the UI thread. Now: every directory call runs in `Task.Run` with a 20 s limit
  (`WaitAsync`), domain membership is read in the background, `WindowsDomainProvider` turns every failure into an `IdentityException`
  with a code (Unreachable, Timeout, DomainError, NotJoined…) and logs it, the view model catches everything and shows a translated
  message, and `Changed` is marshalled to the UI thread. The form has an optional *domain controller / domain* field.
- **"Create profile" did nothing visible:** with an empty name it only set an English error message at the very bottom of a long page.
  It now opens a profile dialog (name, nickname, avatar grid, optional PIN; *Create* is disabled until a name is typed), creates the
  key pair, signs in and updates the sidebar status; messages appear right under the current user. Dialogs are created by one factory
  (window theme and reading direction, one dialog at a time).
- Tests: `LogTests` (8), `IdentityViewModelTests` (10), `DiagnosticsSettingsTests`, UI `LanguageCycleTests` (12 languages in a row:
  settings menu, sidebar, profile status, tab close button), updated `CollaborationFlowTests` (profile dialog).

### Phase 2 — themes, transparency, tabs, settings window, alignment ✅
- **White text on white (light theme):** the page title overrode `TextControlForegroundFocused` with a `StaticResource` alias of
  `TextFillColorPrimaryBrush`, frozen at load time in the *application* theme (Windows dark → white). The alias is gone, the app
  starts in the saved theme (`Application.RequestedTheme` set in the `App` constructor), and menus/flyouts get one background brush
  per theme dictionary (before: one brush for the current theme on every popup, so a light menu could carry dark-theme white text).
  UI test `ThemeContrastTests` measures rendered pixels: typed title and block text ≥ 4.5:1 in light/dark, with and without gradient.
- **Dark-theme gradient looked switched off:** the dark lightness band (10–22%) was filled in reverse order, so light hues (yellow,
  cyan) landed at 10% where the gamut leaves no chroma (black), and chroma was scaled down twice. The order is kept now and each
  colored stop keeps ≥ 50% of the chroma the gamut allows (`DarkGradientTests`). The palette is applied to the settings menu too.
- **Transparency only on chrome:** the page (`PageView` root) and the active tab use the opaque `SkaldaPageBackground`
  (#FFFFFF / #1E1E1E); the settings content uses `SkaldaSettingsContentBackground`; material and gradient show only in the title bar,
  sidebar, tab strip, settings menu and popups. Found on the way: the `TabView` was 103 px shorter than its area (default
  `VerticalAlignment` Top), so the window background showed under every page; it is stretched now (the contrast test checks the
  page reaches the window bottom and is the exact page color).
- **Tabs:** active = opaque page color with a thin outline and full-contrast title; inactive = translucent (#59FFFFFF / #1FFFFFFF),
  softer text, a stronger veil on hover.
- **Appearance page:** *Reset appearance to defaults* (theme, material, tint, luminosity, transparency, gradient incl. grain,
  density, text width; saved themes kept; applied at once); material, transparency, intensity and grain moved into a collapsed
  *Experimental* expander; every slider sits in one 320 px column with its value on the right (they used to size to their header).
- **Settings window:** fixed 1000 × 720 (shrinks only to fit the window), 260 px menu, only the right page scrolls.
- **One search:** the sidebar search button is removed (Ctrl+P in the title bar stays). Sidebar footer buttons (profile, templates,
  trash, settings) share one style: 36 px high, 20 px icon column, the same left edge. Search dialog: "Include trash" checkbox and the
  heading sit on one centre line.

### Phase 3 — page header, covers, databases, templates, examples ✅
- **Cover picker** (`CoverPicker`): tabs Gradients (16), Colors (16), Patterns (6 procedural, `Skalda.Core.Theming.CoverPattern`, no
  third-party images), Upload (image, reposition slider that previews while dragging and saves on release, remove). "Add cover"
  opens it too. Image covers are an `Image` moved by `CoverOffset` (it used to be a centered brush).
- **Header:** breadcrumbs and page actions moved to a top bar above the cover; the page icon overlaps the cover's lower edge by half.
- **Databases from the UI:** sidebar `▾` menu → Page / Database (Table, Board, Calendar, Gallery, List, Timeline) / From template;
  a new empty page offers the same in one click (`DatabaseKit.Convert` turns the page itself into a database; a template takes the
  empty page's place); the slash menu (and the `+` next to a block) inserts inline Table/Board/Calendar/List/Gallery/Timeline.
  `DatabaseKit.Create` adds what a view needs (status for boards, dates for calendar/timeline). The view switcher shows a Windows
  11 style accent pill under the active view and a short neutral pill on hover; `+` adds views (it existed, unchanged).
- **Template gallery** (sidebar *Templates*, *From template…*): task tracker (all six views, formula, filtered view), content
  calendar, knowledge base (with subpages), meeting notes, project timeline, to-dos & habits (inline habit database).
- **Examples** (`DemoContent`): "Skalda examples" section with *Welcome to Skalda* (formatted text, callout, to-dos, toggle, code,
  quote, columns), *Task tracker (database example)* (8 rows in the current month, 7 views, formula, filter) and *Calendar and plan
  for the month* (linked calendar view + goals). Created in every new vault (`--no-demo` / `SKALDA_NO_DEMO=1` skip it; UI tests pass
  it unless they ask for `--demo`) and from Settings ▸ General ▸ *Add example pages*.
- Strings: `tools/add-strings.py` + `tools/strings/*.json` (English everywhere, Russian translated).

### Phase 4 — sweep ✅
- Subscriptions that outlived their view: closed tabs stayed subscribed to `Workspace.Comments.Changed` (`PageTabViewModel.Detach`),
  block views to their page's comment reloads (now only while loaded), language listeners of `AccountsPanel`, `ColorWheelView`,
  `PageView` (now `Loaded`/`Unloaded`).
- Buttons: a scan of every XAML and code-built button found none without a click handler, command or flyout.
- Blocking calls: directory/network work runs off the UI thread with a time limit; SQLite stays synchronous by design (single
  writer, milliseconds per query, see Stage 7 numbers).

## Stage 10 — Identity, comments, revision history ✅ (2026-11-24, `v0.3.0-pre-alpha.3`)

**Core**
- `Identity`: `Ed25519` (RFC 8032 on `BigInteger`, no new package; both RFC vectors checked), `DomainAccountName` (`DOMAIN\user`,
  UPN, bare name, NetBIOS/DNS rules) and `SecurityId` (text and binary SIDs, domain/RID parts), `IdentityService`
  (`profiles.json`, PBKDF2 PIN, protected seed, domain adopt/sign-in), `IDomainProvider`, `ISecretProtector`, `AuthorInfo`.
  `Workspace.Author` stamps comments and revisions.
- Schema **v2** (`Migrations`): `comment_threads`, `comments`, `comment_reactions`, `revisions`.
- `Comments`: `CommentService` + `CommentAnchor.Rebase` (offsets follow edits; thread is *detached* when its words are gone).
- `Revisions`: `RevisionService` (log written from `Workspace.ApplyRecorded`, grouping window 30 s, signature per entry,
  `RestoreBlockVersion`, `RestorePageVersion`), `TextDiff`.

**Windows / UI** (`Skalda.UI.WinUI`): `DpapiSecretProtector`, `WindowsDomainProvider` (`NetGetJoinInformation`, Windows token,
`System.DirectoryServices.AccountManagement` 11.0.0 for details and `ValidateCredentials`), `AccountsPanel` (Settings ▸ Accounts),
sidebar status button, `CommentsPanel`, `HistoryPanel`, comment badge + pop-over + soft marker in `BlockView`, page header buttons.
View models: `IdentityViewModel`, `PageCommentsViewModel`, `PageHistoryViewModel`, `PageTabViewModel.SidePanel`.
81 new interface strings in all 12 dictionaries (Russian translated, the rest English; `tools/add-stage10-strings.py`).

**Decisions and deviations**
- Domain sign-in uses `PrincipalContext.ValidateCredentials` (not `LogonUser`), so no Windows logon session is created.
- The Ed25519 code is plain managed code (not constant-time); it protects an edit log, not against a local side-channel attacker.
- `RestoreBlock`/`RestorePage` are named `RestoreBlockVersion`/`RestorePageVersion` (an operation type `RestoreBlock` already exists).
- "Access rights" changes are not logged: there is no permission system yet. Database views and templates are not logged either.
- A fragment edit is reduced to one changed region (common prefix/suffix); two separate edits at once (a paste with several
  changes) are handled as their span.
- The comments panel and the history panel are built in code (like the database views). A `Grid` with an AutomationId is not in
  the UIA tree, so UI tests look for a child (`ShowResolvedSwitch`, `HistoryAuthorFilter`).

**Tests:** Core 493 (+78), ViewModels 178 (+9), UI 77 (+2: profile creation and panels), Setup 21 (unchanged).

**Not done / not verified:** no real Samba or Windows domain controller was available: domain code is covered by fakes, parsing
tests and a build against the real APIs, not by a live sign-in; the marker colors and the diff look were not reviewed by eye on
screen in the dark theme; selecting text by mouse and commenting it was not driven through UI Automation (the logic is tested in
Core and the view models); translations of the new strings exist for Russian only; the log does not record permission changes.

## Stage 9 — Materials and gradient themes ✅ (2026-11-24, `v0.2.0-pre-alpha.2`)

**Core (`Skalda.Core/Theming`)**: `ColorSpace` (sRGB ⇄ OKLab ⇄ OKLCH, gamut mapping by chroma reduction, OKLab mixing), `Wcag`, `ThemeSpec` +
`ThemeSerializer` (`skalda-theme` JSON, validated), `Harmony` (analogous, complementary, split-complementary, triadic, custom), `GradientEngine`
(light: lightness 88–97%, soft chroma; dark: inverted into 10–22%, hue kept; text/accent pushed to ≥4.5:1 on every stop), `ColorWheel`, `Grain`, presets.

**View models**: `AppearanceSettings` (backdrop, tint, luminosity, translucent sidebar/popups, active gradient, saved themes),
`SettingsViewModel.Theming.cs`, `MainViewModel.AppearanceChanged`. Dragging a point previews live and saves on release.

**WinUI**: `SkaldaBackdrop` (Mica / Mica Alt / Acrylic controllers, `IsSupported()` checks, solid fallback plus a notice), `MainWindow.Appearance.cs`
(gradient layer, grain, sidebar brush, acrylic or solid popups), `ColorWheelView` (native disc, 1–3 draggable points, keyboard, HEX boxes, +/−),
sliders, presets, JSON save/export/import, live light/dark preview with measured contrast.

**Decisions and deviations**
- `SystemBackdropElement` was not used (availability in the pinned SDK was not verified): translucent panels use `AcrylicBrush`; the sidebar is transparent
  so the window material shows through.
- Win2D was not used; the disc and the grain are plain bitmaps written from Core code. The grain is one 1024×1024 tile whose opacity is the slider.
- Windows' own text colors stay on controls; the lightness bands guarantee 4.5:1 for them (a test checks every preset). Generated text/accent colors
  appear in the preview only.
- A first version made light-theme chroma saturate immediately (fixed chroma at 88–97% lightness); chroma is now relative to the gamut so the slider works.

**Tests**: Core 415 (+72), ViewModels 169 (+13), UI 75 (+3 appearance flow; the 72 earlier ones, including the 36-case layout audit over the new page, passed).

**Not done / not verified**: translations of the 55 new `thm.*` strings exist for Russian only (other languages show English; the dictionary tests accept
this); no check on a machine without Mica/Acrylic support (only the `IsSupported()` logic); grain softness at 4K+ and the look of each zone were not
reviewed by eye on screen; the wheel's drag was not UI-tested (no UIA peer), only its math and the view-model path.

## Stage 8 — Settings, localization, adaptive layout, installer ✅ (2026-11-24, `v0.1.0-pre-alpha.1`)

**Toolchain note:** the PC had no .NET SDK (only the runtime); .NET SDK 10.0.404 was installed with
`winget install Microsoft.DotNet.SDK.10`. Git 2.56 and GitHub CLI 2.105 were already present.

**1. Settings hub** (`Skalda.ViewModels/Settings/SettingsViewModel`, `Views/SettingsView`)
- Overlay over the window (like search/trash), so open tabs are never touched. Opens from the sidebar button and
  `Ctrl+,` (raw key 188: it has no `VirtualKey` name), `Esc` closes. Left menu with the 8 categories; below 760 DIPs the menu
  becomes a drop-down and the panel fills the window.
- All values live in `AppSettings` (`settings.json`): `language`, `appearance`, `account`, `backup`, `collaboration`,
  `calendar`, `ai`. Each setter saves at once through `MainViewModel.SaveSettings()` and applies at once.
- **Functional:** language, theme, density, text-width limit, start-collapsed sidebar, backup now / on start
  (`BackupService`: Skalda archive of all root pages, interval + retention, runs 5 s after start), backup folder,
  open/create vault, imports. **Stored only (feature missing):** accounts and domain, LAN collaboration, calendars and
  reminders, AI assistant; the page shows an info bar saying so.

**2. Localization** (`Skalda.Core/Localization`)
- `ILocalizationService` + `LocalizationService`: embedded JSON dictionaries (`Strings/<tag>.json`, 489 keys), plain keys and
  plural objects (CLDR categories), fallback to en-US, culture-aware dates/numbers/file sizes, Arabic uses the Gregorian calendar.
  `L` is the ambient accessor for code without an instance (`L.T("key")`, `L.Plural("key", n)`); the app sets `L.Service` at startup.
- XAML uses the attached properties in `Helpers/Loc.cs` (`h:Loc.Text|Content|Header|Placeholder|Tooltip|AutomationName="key"`).
  Elements are tracked weakly and re-translated on `LanguageChanged`; view models re-translate what they hold and raise
  `LocalizationRefreshed` (database views, which are built in code, rebuild on it).
- Language is `auto` by default (the system language is detected at every start; `zh-TW`→`zh-CN`, `pt-PT`→`pt-BR`,
  anything unknown→`en-US`). `--language <tag>` / `SKALDA_LANGUAGE` override it for one run (UI tests use `en-US`).
- Arabic: `RootGrid.FlowDirection = RightToLeft`; the title bar stays left-to-right (caption buttons stay on the right);
  the splitter drag direction is inverted.
- **Guards:** `DictionaryTests` (12 languages: same keys as en-US, no empty values, same `{n}` placeholders, right plural
  categories), `PluralTests`, `LocalizationCoverageTests` (every `L.T`/`h:Loc` key exists; no literal user text in XAML;
  no literal messages in `ShowError`/dialogs).
- Not translated by design: page/database names typed by the user, undo-history labels, raw system exception texts.

**3. Adaptive layout** (`Skalda.ViewModels/Layout/AdaptiveLayoutManager`)
- Breakpoints in DIPs (Windows scaling is already folded in): **Compact** < 1366 wide or < 760 high; **Standard** < 2200;
  **Expanded** < 3200; **Ultra** ≥ 3200. Above 3840 DIPs the root is magnified (`UiZoom` = width/3840, max 4) so an 8K/16K screen
  at low scaling is not microscopic. `MainViewModel.Metrics` is bound by the views.
- Compact: floating sidebar (closes after a choice; not saved as the preference), database toolbar in a `CommandBar` with
  dynamic overflow on its own row, first table column frozen (translate transform on scroll), column blocks stack under
  1100 DIPs. All sizes: min click target 32×32 (implicit styles for `Button`/`ToggleButton`/Accent), text column limited to
  900/1000/1100 unless *Full width* or the limit is turned off.
- Vector only: the title-bar logo is a `PathIcon`; icons are `FontIcon`. (The `.ico` is only the window/taskbar icon.)
- Virtualization/FPS: unchanged mechanism (virtualized block list, tables/boards/lists realize at most 50 rows per group
  and offer "Load more"), so realized controls do not grow with the viewport. No FPS measurement was done at 8K/16K.
- Initial window is 1440×900 DIPs, capped at 95% of the work area.

**Layout audit and UI tests**
- `--viewport WxH@S` (physical pixels, scale in %) simulates a screen; `--audit-out <file>` walks the live visual tree on every
  screen (pages, 6 database views, 8 settings pages, search, trash, floating sidebar) and writes JSON, then exits
  (`Services/LayoutAuditRunner`). Checks: `OFFSCREEN`, `CLIPPED_TEXT`, `CLIPPED_BY_PARENT`, `TRIMMED_UI_TEXT`, `OVERLAP`, `SMALL_TARGET`.
- `ResolutionAuditTests` runs it at 1024×600, 1280×720, 1920×1080, 3840×2160, 7680×4320, 15360×8640 at DPI 100–400% and in
  ru/de/ar/ja/fr: 36 tests, zero findings. The seeded vault has a Tasks database in all six views and a page with
  most block types, three columns and a table. `SKALDA_SEED_AUDIT=1` writes that vault to `%TEMP%\skalda-audit-seed`.
- Bugs this audit found and fixed: tab titles clipped without an ellipsis (StackPanel instead of Grid), settings menu text cut
  in Russian, table/cell buttons 30 px high, accent buttons 27 px high, the TabView "+" button 24 px high, OS-language
  "On/Off" labels on toggles (hidden).
- **Honest limit:** 7680×4320 and 15360×8640 are simulated layouts (the window is a normal one); nothing was rendered on an
  8K/16K display.

**4. Installer and release** (`src/Skalda.Setup`, `scripts/release-milestone.ps1`)
- `Skalda.Setup.exe`: WinForms, self-contained single file, about 47 MB. Downloads `Skalda-v<ver>-win-x64.zip` from the release,
  verifies SHA-256 (baked in at build time), extracts to a staging folder and swaps it in (the old version comes back if the swap
  fails), copies itself as the uninstaller, adds Desktop/Start-menu shortcuts and an HKCU "Apps & features" entry. Refuses
  system and personal folders, protects against zip-slip, only https (or loopback) downloads. Per-user, no UAC.
  CLI: `--silent --dir --payload --sha256 --no-launch --uninstall --lang --log`.
- `Skalda.Setup.Tests`: 21 tests (engine against a fake package in temp folders and a temp registry key, a local HTTP server, the
  real exe's exit codes).
- Release script steps and safety: see its header. `-NoPublish` builds everything without touching git.

**Tests at the end of this stage:** Core 343, ViewModels 156, Setup 21, UI 72 — 592 green. The release dry run (`-NoPublish`)
built the 105 MB app zip and the 46.9 MB installer; the installer was run silently on that zip and the installed `Skalda.exe` passed the
layout audit; the uninstall removed it.

## Stage 7 — Test, audit, release build ✅ (2026-11-23)

**Performance** (vault with a 2,000-block page, a 5,000-row database with a formula, 1,000 pages;
`PerfProbe` in the view-model tests and `PerfUiProbe` in the UI tests, both opt-in):

| | Before | After |
|---|---|---|
| Open a 2,000-block page | ~18 s | ~0.4 s |
| Start with the 5,000-row table open | hung at 100% CPU, >3 GB | ~4 s, 350 MB |
| Start with 1,000 pages in the tree | 7 s | 2 s |
| Keystroke on a 2,000-block page (VM) | 70 ms | 17 ms |
| Query 5,000 rows (filter, sort, group, formula) | 100–120 ms | ~85 ms |
| Open the page with the 5,000-row table | ~3 s | ~1 s |

What changed: a virtualized block list, paged database rows ("Load more", 50 per page), lazy text/date
cells, a tree that scrolls itself, cached parsing of property config, fast paths for scalar cells, one query
per page refresh, and no refresh of databases that a change can't affect.

**Security review:** SQL is parameterized (the only interpolated pieces are fixed column lists and the table
names inside `SubtreeCapture`); asset extensions are whitelisted and file names come from the content hash;
only http/https links are opened. Fixed: zip bombs (`ZipLimits`, tested) and launching executable
attachments (`SafeOpen`).

**Accessibility:** a scan of the live UI found seven controls without a name (sidebar search, trash and
settings buttons, add icon and add cover, the code box and the block-selection helper); all are named now
and `AccessibilityTests` keeps it that way.

**Release build:** `dotnet publish src/Skalda.UI.WinUI -c Release -o dist/Skalda` (self-contained,
ReadyToRun, 284 MB, 443 files, `dist/Skalda/Skalda.exe`). The whole UI suite also ran against that build
(`SKALDA_UI_TEST_DIST=1`): 29/29.

**Tests:** 318 green on the Debug build, twice in a row: Core 221, ViewModels 68, UI 29. Build: 0 warnings,
0 errors. The real vault (`Documents\Skalda`) and settings were never touched.

**Not covered / known limitations:**
- Drag-and-drop (tree, blocks, board cards, file drop) was not checked by hand: synthetic drag through UIA is
  unreliable. Its logic is unit-tested.
- Screen reader behavior was checked through UIA names only, not with Narrator or NVDA.
- UI tests need an unlocked desktop in the foreground; when another window takes focus a run can fail at
  random (one run of five did). `Kbd` re-foregrounds the window before every key.
- A query still reads all rows of a database (about 85 ms per 5,000); only the display is paged.
- No code signing and no installer: the build is a portable folder.
## Stage 6 — Notion compatibility ✅ (2026-11-23)

**Added (`Skalda.Core/NotionCompat`):**
- `NotionImporter` imports Notion's **Markdown & CSV** export from a .zip (including the nested
  "Export-…-Part-N.zip"), an unzipped folder, or a single .md/.csv/.html file:
  - Page tree from "Title &lt;32-hex id&gt;" names and their sibling folders.
  - A subpage is placed where its link line was; unlinked subpages are appended.
  - Links between exported pages become page mentions (with backlinks).
  - Attachments go into the vault's asset store.
  - Databases come from CSV. `_all.csv` is preferred, and types are inferred: number, date (Notion's
    "January 5, 2026 3:00 PM → …"), checkbox, URL, email, select, multi-select, status with groups.
    Row content comes from the row .md files; property lines are skipped.
  - Zip entries that point outside the target folder are skipped and reported.
  - The whole import is one undo step (`Editor.Group`), rolled back on failure.
- `NotionMarkdown` reads Notion's Markdown: headings, soft line breaks, lists with nesting by
  indentation, to-dos, quotes, `<aside>` callouts with icon, code fences (language normalised), `$$`
  equations, dividers, pipe tables (escaped `\|`), images/files/page links, bare URLs (bookmarks),
  inline marks/links/`$equations$`, and backslash escapes.
- `NotionHtml` + `HtmlDom` (a small tolerant parser) read Notion's **HTML** export: title and icon,
  headings, paragraphs with marks/highlight colors/links/mentions/equations, nested lists, to-dos,
  toggles (and toggle headings), callouts, code, images with captions, KaTeX equations, links to pages,
  simple tables and columns. `table.collection-content` becomes a database whose rows are the linked
  row pages; an HTML file that is only a collection table becomes the database itself.
- `MarkdownExporter` / `HtmlExporter` write the same layout as Notion: "Title id.md/.html", databases as
  CSV, row pages with property lines/table, attachments copied next to the page, mentions as relative
  links, to a folder or a .zip.
- `SkaldaJson` is a lossless .zip with `skalda.json` and `assets/`: every row of the exported subtrees
  (blocks, page meta, schema, values, views, templates). Import gives everything new ids, remaps
  references inside the subtree, can run twice, and is one undoable `InsertSubtree`. Only real columns
  (`PRAGMA table_info`) ever reach SQL; a hostile column name is dropped (tested).
- `NotionApi` maps the Notion API JSON both ways: rich text (annotations, colors, links, page/date
  mentions, equations), blocks (nested children, toggleable headings, callout icons, tables, columns,
  synced blocks, child pages/databases), property schemas (status groups included) and page property
  values. It imports a saved page response, block list, or a database with "rows", and exports
  `ExportPage`/`ExportDatabase`.
- **UI:** Settings ▸ "Import from Notion or Skalda…" (the format is detected: Skalda zip, API .json, or
  Notion export) and "Import a Notion export folder…"; page menu ▸ Export (Markdown & CSV, HTML, Skalda
  backup, Notion API JSON) via the new `IDialogService.PickSaveFileAsync`. A success notice shows the
  import summary. A `--import <path>` launch option imports at startup.

**Bugs found and fixed:**
- **Undoing a database creation threw** ("The title property cannot be removed"). This was a latent
  Stage 2 bug: the inverse of adding the title property is now allowed to remove it (`AllowTitle`), while
  users still cannot. Regression test added.
- Escaped `\$` right before an inline equation hid the equation on import. Escapes are now protected
  before equations are detected.
- The Markdown exporter doubled a single space between formatted runs.
- UI tests failed at random when another window took the foreground (keys went elsewhere). The `Kbd`
  wrapper brings the app window back before every keystroke. This is a test-only change; afterwards three
  full UI runs in a row were green.

**Tests:** `dotnet test Skalda.sln` gave 310/310 green:
- Core 220 (+18 NotionCompat): a realistic Markdown/CSV zip with a nested zip, CSV type inference and
  row content, one-step undo, group rollback, an HTML export, zip-slip, Markdown/HTML/Skalda round-trips,
  Skalda JSON safety, API rich text/blocks/database/page.
- ViewModels 65 (+7): import command, error, export in all four formats with re-import, launch option.
- UI 25 (+1): `--import` of a Notion zip shows the page, the database rows and the summary.

**Known limitations (to revisit):**
- CSV has no type information. Relation, rollup, formula and person columns import as text or select,
  and relations between imported databases are not rebuilt.
- Page icons and covers are not in Notion's Markdown export (the HTML export has icons).
- Notion-hosted files in API JSON become bookmarks (the app is offline, nothing is downloaded).
- The Markdown export keeps toggles as bulleted items and drops underline (the Notion format can't hold
  them). Use the Skalda backup for a lossless copy.

**Next:** Stage 7 (done, see above).

## Stage 5 — Database UI ✅ (2026-11-23)

**Added:**
- **ViewModels (`Databases/`):**
  - `DatabaseViewModel` covers one database: a full page, an inline block, or a linked view with its own
    views.
    - View tabs: add, rename, change layout, delete (the last view is protected).
    - The query of the selected view, with columns, rows, groups and calculations.
    - Search, a flat filter editor (AND/OR, operators per property type), sorts, grouping (hide empty,
      date granularity).
    - Property visibility, order and width; calculations; card preview and size; calendar/timeline date
      properties.
    - Schema: add each property type (relation to any database, two-way to others; rollup over a
      relation), rename, change type (values converted by Core), confirmed undoable delete, number
      format, formula (checked, error position shown), rollup and relation target, options.
    - Rows: add (into a board group or calendar day), board move between groups, manual reorder, move to
      a date, open, delete.
    - Calendar: 6×7 month grid with multi-day spans. Timeline: 42-day window with start/end bars.
  - `CellViewModel`, `DisplayFormat` (number formats, dates, chips, type labels and glyphs) and
    `CellEditor` (text, number parsing, options with create, multi-select toggle, date, relation,
    files).
  - `PageTabViewModel`: full-page databases get a `Database`; row pages get `RowProperties`
    (title excluded) and "Add a property".
  - Block editor: inline databases and linked views (`/linked`; chosen with `IDialogService.ChooseAsync`)
    are embedded in the page with their own `DatabaseViewModel`.
- **WinUI (`Views/Database/`):**
  - `DatabaseView` has view tabs (with a context menu), a toolbar (search, filter, sort, group,
    properties, New) and active filter/sort chips.
  - Six bodies: table (column header menus, title cell with Open, row menu, New row, calculation footer,
    grouped sections), board (lanes, cards, drag between lanes), gallery (cover images, sizes), list,
    calendar (navigation, add on a day, drag to another day) and timeline.
  - `CellView` edits in place: text and number boxes commit on Enter or blur, plus checkbox, date
    picker, and option, relation and file editors.
  - `DbUi` holds the factory helpers.
  - `PageView` shows the full-page database (always full width) and the row properties panel.
    `BlockView` embeds inline databases. `DialogService.ChooseAsync` is the list picker.

**Bugs found and fixed:**
- `SelectedView` kept the old tab record after a rename or layout change.
- Date pickers followed the system locale inside the English UI. The timeline header also used the
  system culture.
- Full-page tables were clipped at the 900 px text width.

**Tests:** `dotnet test Skalda.sln` gave 283/283 green, twice in a row: Core 201, ViewModels 58 (+17
database view tests), UI 24 (+5 `DatabaseFlowTests` that verify stored data: new row title and number
cell, select option create, board/calendar/timeline render, row page property edit, inline database
from the slash menu). `DatabaseProbe` writes screenshots of all six views (`SKALDA_SCREENSHOTS=1`).

**Known limitations (to revisit):**
- Database views are rebuilt in code on every change and are not virtualised. Fine for hundreds of rows;
  measure in Stage 7.
- Board, calendar and gallery drag-and-drop work by hand but have no UI tests (UIA drag is unreliable).
  The VM logic is unit-tested.
- Filters are edited as one flat AND/OR group. Nested filters (e.g. imported from Notion) are shown as
  "advanced" and can only be cleared.
- Database templates have no UI yet (Core supports them). Formulas are edited in a plain prompt
  (`FormulaEngine.Check` reports errors).
- Non-table views show only the title until properties are enabled in "Properties".

**Next (Stage 6):** Notion compatibility: import of a Notion export ZIP (Markdown + CSV, HTML) into
pages, blocks and databases; export to Markdown/CSV/HTML/JSON; Notion API JSON mapping; round-trip
tests.
## Stage 4 — Block editor ✅ (2026-11-23)

**Added:**
- **Core:**
  - `Model/RichTextEditing`: slice, insert, delete, toggle marks and set links. Mention, date and
    equation spans are atomic, so splitting and joining never duplicates or drops them.
  - `Editing/MarkdownShortcuts`: block shortcuts (`#`, `##`, `###`, `-`/`*`/`+`, `1.`, `[]`/`[x]`, `>`
    toggle, `"` quote, ```` ``` ```` code, `---` divider, `$$` equation) and inline ones (`**bold**`,
    `*italic*`/`_italic_`, `` `code` ``, `~~strike~~`). `ParseInline` turns Markdown into rich text.
  - `Editing/BlockCommands`: split (Enter), merge (Backspace/Delete), indent/outdent, turn into (including
    page: the subpage takes over the block's children), duplicate, move before/after/inside or by one,
    delete, and insert.
  - `Editing/PlainTextBlocks`: paste of plain text or Markdown becomes blocks (nesting by indentation,
    fenced code, GitHub task items); copy turns blocks into Markdown, and the two round-trip.
  - `DatabaseService.ToLocalNow()`.
- **ViewModels (`BlockEditor/`):**
  - `PageEditorViewModel`, `BlockViewModel` and `BlockCatalog` (slash menu, turn into, colors, code
    languages).
  - Typing is buffered and committed after a pause, so one pause is one undo step. Pending typing is
    always flushed before any structural edit, so undo never loses text.
  - Keys: Enter, Backspace, Delete, Tab/Shift+Tab, arrow navigation, and Ctrl+Shift+↑/↓ to move a block.
  - Slash menu with filtering; @-mentions of pages (they create backlinks) and dates.
  - Block selection (Esc, Shift, Ctrl+A) with delete, duplicate, copy and cut. Multi-line paste.
  - Toggles, to-dos, callout icons, code languages, equations, bookmarks, tables, columns, synced blocks,
    table of contents, and image/file blocks (picker, drag-and-drop, clipboard image → vault assets).
  - Page lock makes the editor read-only. Enter in the title moves the caret to the first block.
    Cover images can be uploaded.
- **WinUI:**
  - `BlockView`: one block plus its children; the gutter has + and a drag handle with a menu.
  - `PageEditorView`: flush timer (400 ms), focus requests, the slash/mention popup, selection keys and
    file drops.
  - `RichTextBridge`: RichEditBox ⇄ `RichText` without loss. Marks become formatting; mentions, dates and
    equations become `skalda:` links; a position map hides link targets from caret positions.

**Bugs found with FlaUI and fixed** (the rules are in ARCHITECTURE.md → Editor text and focus):
- A `BlockView` template inside `BlockView` XAML overflowed the stack, and `{Binding}` templates passed
  the wrong DataContext. Block lists now use an `ItemsControl` with a shared template that is set from code.
- `TextChanged` is coalesced, so shortcuts and Enter acted on stale text. The model is now updated
  synchronously from `TextChanging`, and the document is synced before structural keys.
- Focus after Enter or a shortcut arrived after the next keystrokes. Focus is now applied synchronously
  when possible, and retries run at High priority.
- A reload from the model could drop keystrokes. Text the user typed but had not reported yet is never
  overwritten (`_lastSent` / `_lastCodeSent`).
- Redo looked like typing (screen ≠ last sent) and overwrote the restored text.
- After ```` ``` ````, keys typed before the code box had focus landed in the hidden rich editor. They are
  now forwarded to the code block.
- Typing continued in bold after `**bold**`. The typing marks are reset.

**Tests:** `dotnet test Skalda.sln` gave 260/260 green, twice in a row: Core 201, ViewModels 41, UI 18.
New UI tests: `EditorFlowTests` (shortcuts, lists and marks persisted; slash menu and to-do; undo/redo
and Backspace merge; Tab nesting and block-menu delete). `VaultReader` checks what was stored after the
app closes. `EditorProbe` writes screenshots with `SKALDA_SCREENSHOTS=1`.

**Known limitations (to revisit):**
- Block drag-and-drop and file drop are implemented but not covered by UI tests (synthetic drag through
  UIA is unreliable).
- Equations are shown as TeX source, not rendered. Bookmarks show the host and URL only (no fetching:
  the app is offline).
- Synced blocks: references render the source's children read-only from the source; creating a
  reference ("copy synced block") has no UI yet.
- Large pages are not virtualised (`ItemsControl`). Measure in Stage 7.
- Selection across several blocks with the mouse is not supported (use Esc + Shift+↑/↓).

**Next (Stage 5):** the database UI, with table, board, gallery, list, calendar and timeline views over
`DatabaseService.Query`. It covers property editing, filters, sorts and grouping, and inline databases
and linked views inside pages.
## Stage 3 — WinUI shell ✅ (2026-11-23)

**Decision:** the view models live in a new platform-neutral project, `src/Skalda.ViewModels`
(net10.0 + CommunityToolkit.Mvvm), instead of a folder inside the WinUI app. The shell's behaviour
is unit-tested without a window, and `ArchitectureTests` keep the project free of WinUI.
ARCHITECTURE.md is updated.

**Added:**
- `Skalda.ViewModels`:
  - `MainViewModel`: tabs, undo/redo, theme, sidebar width and collapse, vault switching, errors
  - `SidebarViewModel`/`PageNodeViewModel`: tree and favorites reconciled in place, drag-and-drop move,
    rename, favorite, delete, add subpage
  - `PageTabViewModel`: header, layout options, breadcrumbs, content preview
  - `SearchViewModel`: results as you type, snippets, recent pages, include trash
  - `TrashViewModel`: filter, undoable restore, confirmed purge and empty
  - `AppSettings`/`SettingsStore`: atomic writes; a corrupt file is kept as `.bad`
  - `LaunchOptions`, `VaultLauncher` (vault choice and welcome seed), `IDialogService`
- `Skalda.Core`: `BlockStore.GetPageTree()` (the whole sidebar in one query; database rows excluded).
- `Skalda.UI.WinUI`:
  - `MainWindow`: title bar with search/undo/redo; sidebar with search, favorites, page tree, trash,
    settings (theme, open/create vault, recent vaults) and storage status; resize splitter; `TabView`;
    error InfoBar; search and trash overlays; shortcuts
  - `PageView`: cover, emoji icon picker, in-place title, page menu, breadcrumbs, preview
  - `DialogService`: ContentDialog and the Windows App SDK `FolderPicker`
  - `App`: startup, fallback vault, window per vault
- UI test infrastructure:
  - `AppSession` launches the real exe with `--vault`/`--settings-dir` in a temp folder, so tests never
    touch the user's vault or settings.
  - `Screenshot()` uses `PrintWindow(PW_RENDERFULLCONTENT)` and works even when other windows cover Skalda.
  - `ScreenshotProbe` runs only with `SKALDA_SCREENSHOTS=1` and writes to `%TEMP%\skalda-ui-screenshots`.

**Bugs found and fixed during the stage:**
- Setting `Theme` in the `MainViewModel` constructor saved settings before the tabs were loaded and
  wiped the saved open tabs. Saving is now suppressed during construction (covered by a restart test).
- A refresh while typing a title could overwrite the typed text. `IsEditingTitle` now protects it.
- The tab icon did not update after the page icon changed. The emoji now lives in the tab header.
- `Ctrl+\` was not matched by `KeyboardAccelerator` (VK 220 has no name). It is now a raw `KeyDown` handler.

**Tests:** `dotnet test Skalda.sln` gave 193/193 green:
- Core 163
- ViewModels 17: seeding, create/rename/undo, subpages, drag-and-drop including cycle rejection,
  favorites, header options, trash, purge confirmation, prompt rename, search, tabs, restart
  persistence, vault switching, settings recovery, architecture
- UI 13 (FlaUI against the real exe): launch, welcome page, maximize, new page, persistence across
  restart, Ctrl+P search, Esc, trash and restore, undo/redo buttons, sidebar toggle, cover/icon,
  Ctrl+W empty state. The 13th is the screenshot probe, which does nothing unless enabled.

Build: 0 warnings, 0 errors. Checked visually through screenshots (welcome page, cover and icon,
search overlay, trash). After the runs, `Documents\Skalda` and `%LOCALAPPDATA%\Skalda` do not exist.

**Known limitations (to revisit):**
- Drag-and-drop in the tree is implemented and its logic is unit-tested, but there is no automated
  UI test: synthetic drag through UIA is unreliable. Check it by hand in Stage 7.
- Asset covers and icons (`asset:<hash>`) render as a neutral placeholder. Image upload comes with
  Stage 4 (image/file blocks).
- Page content is a read-only preview. `Locked` only makes the title read-only for now.
- Cover reposition (`cover_offset`) has no UI yet.

**Next (Stage 4):** the block editor in `PageView`:
- A virtualised list of block controls with `RichEditBox` for text blocks
- Typing debounced into operations (about 400 ms), Enter/Backspace splitting and merging
- Slash menu, Markdown shortcuts, inline marks, mentions
- Indent and outdent, drag handles, multi-block selection, "turn into"
- Todo, toggle, callout, code, divider, image/file (assets), columns
- Tests in the ViewModels project and FlaUI

## Stage 2 — Core data layer ✅

Split into sub-stages: **2a** storage foundation ✅ · **2b** database engine ✅ · **2c** formula language ✅.

### 2c — Formula language ✅ (2026-11-23)

**Added `Skalda.Core/Formulas`:**
- `Syntax`: the lexer, AST and Pratt parser.
  - Literals: numbers (including `1e3` and `.5`), strings in `"…"` / `'…'` / curly quotes with escapes,
    `true`/`false`, and lists `[…]`.
  - Operators: `+ - * / % ^` (`^` is right-associative; `-2^2 = -4`), `== != < > <= >=`,
    `and/&&`, `or/||`, `not/!`, and `?:`.
  - Method syntax: `a.f(b)` means `f(a, b)`, and `a.f` works without parentheses.
  - Errors carry a character position (for example, "Use '==' to compare values"). Nesting is capped at
    200, so hostile input fails cleanly instead of overflowing the stack.
- `Interpreter`: tree-walking and lazy where it should be: `if`, `ifs`, `and`, `or`, `?:`, `let`, `lets`,
  and `map/filter/find/findIndex/some/every/count/sort(list, key)` with `current` and `index`. Evaluation
  depth is capped. Empty values act as 0 in arithmetic and "" in text, and `+` concatenates when either
  side is text.
- `Builtins` (about 90 functions):
  - Logic: `not`, `empty`, `equal`
  - Math: `round` (rounds half up, like Notion), `floor`/`ceil`/`abs`/`sqrt`/`pow`/`mod`/`ln`/`log10`…,
    `min`/`max`/`sum`/`mean`/`median` over values and lists, `toNumber`, `pi`/`e`
  - Text: `length` (counts grapheme clusters), `contains`, `replace`/`replaceAll`/`test`/`match`
    (regex with a 250 ms timeout), `split`, `join`, `slice`, `pad*`, `repeat`, `upper`/`lower`/`trim`,
    `format`, `concat`, `link`, `style`
  - Dates: `now`, `today`, `dateAdd`/`dateSubtract`/`dateBetween` (years…seconds, whole units truncated),
    `dateRange`, `dateStart`/`dateEnd`, `formatDate` (Moment-style tokens such as `MMMM Do YYYY` and
    `[literal]`), `parseDate`, `year`/`month`/`date`/`day` (1 = Monday)/`week` (ISO)/`hour`/`minute`,
    `timestamp`/`fromTimestamp`
  - Lists: `at` (negative indexes allowed), `first`, `last`, `sort`, `reverse`, `unique`, `flat`,
    `includes`
  - Page: `id()`
- `FormulaEngine`: a parse cache. Evaluation never throws: errors become an `ErrorValue` with a message.
  `FormulaEngine.Check(expr)` is for the editor: it gives validity, the error and its position, and the
  properties referenced through `prop("…")`. `FunctionNames` is for autocomplete.
- Wired in as the default `DatabaseService.FormulaEngine`. Formulas can use other formulas, rollups and
  relations (as page lists), and can be filtered, sorted and converted to text. Circular formulas give
  an error value.

**Tests:** `dotnet test Skalda.sln` gave 165/165 green (Core 163, UI 2). Build: 0 warnings, 0 errors.

**Known limitations (to revisit):**
- `current.prop("x")` on related pages is not supported yet (Notion 2.0 allows it). It needs
  cross-row evaluation in `FormulaContext`.
- `timestamp`/`fromTimestamp` treat wall-clock time as UTC. `style()` drops styling (a formula's value
  is plain text).

**Next (Stage 3):** the WinUI shell on top of `Workspace`:
- Vault open/create, with app settings in `%LOCALAPPDATA%\Skalda\settings.json` (recent vaults, theme)
- Sidebar page tree: favorites, add page, drag to reorder and nest, trash panel
- `TabView` of pages with breadcrumbs, and page header (icon, cover, title)
- Search dialog (Ctrl+P), global Undo/Redo, theme switching
- FlaUI tests for each flow

### 2b — Database engine ✅ (2026-11-23)

**Added `Skalda.Core/Databases` (`Workspace.Databases`):**
- `Value`: the runtime value model, shared with formulas in 2c. Kinds: null, text, number, bool,
  date (start/end/has-time), page, list, error. `ValueComparer` orders values across kinds; text
  comparison ignores case (invariant culture).
- `DbProperty`, `PropertyTypes` (17 types) and `PropertyConfig` builders: options, status with groups,
  number format, relation (target database plus the paired property), rollup, formula.
- `Cells`: the stored JSON format for each type, validation, and conversion to `Value`.
- `DbOperations` (all undoable): `AddProperty`, `RemoveProperty` (values come back on undo),
  `UpdateProperty`, `SetValue` (also bumps last-edited time), `ReplaceValues`, `Add/Update/RemoveView`,
  `Add/Update/RemoveTemplate` (keeps a single default). Also a generic `CompositeOp` in Editing.
- `Evaluator`: computes title, created/last-edited times, relations (only alive related rows count),
  rollups and formulas through the pluggable `IFormulaEngine`. It memoizes per query, and circular
  rollups/formulas give an `ErrorValue` instead of a stack overflow.
- `Filters`: nested AND/OR trees. Text, number, select, list, checkbox and date operators, relative
  dates (`today`, `one_week_ago`…) and `is_within` (past/next week, month, year). A condition on a
  deleted property is ignored.
- `QueryEngine`: filter → sort → group → calculate.
  - Sorts put empty values last in both directions and order select/status by option order. Ties fall
    back to manual order.
  - Grouping works on select/status/multi-select (every option shown, a row can be in several groups),
    checkbox, date (day/week/month/year), relation and text. Groups can be manually ordered, hidden,
    or hidden when empty.
  - Calculations are per view and per group (22 functions in `Aggregates`, shared with rollups).
  - A calendar/timeline date window and the view search box are supported.
- `Views`: `ViewConfig` (filter, sorts, group, property layout and widths, calculations, card, date
  properties). Unknown JSON fields are preserved for forward compatibility. `TemplatePayload` holds a
  title, icon, values and a block tree.
- `DatabaseService`: create a database (title property plus a table view, full-page or inline), add,
  rename, configure and remove properties, two-way relations (`AddRelation`), and type changes that
  convert values (text → select creates options, `"1,250.5 kg"` → 1250.5, `"yes"` → checked, and so on).
  Also add/remove options (removing an option clears it from rows), set values (title writes the page
  title, relations sync their partner), create rows (default or explicit template, explicit values win),
  views with defaults per type (board groups by status, calendar picks a date property), linked views,
  and templates.

**Fixed in 2a code:** two deletions inside the same millisecond could share a `deleted_at`, so
restoring the parent also restored a child trashed separately. `DeleteBlock` now makes the timestamp
unique within the subtree (regression test added).

**Tests:** `dotnet test Skalda.sln` gave 118/118 green (Core 116, UI 2). Build: 0 warnings, 0 errors.

**Known limitations (to revisit):**
- Number grouping uses exact values (no ranges). There is no sub-grouping.
- Snapshots of a row page don't include its property values.
- No query caching yet: each query reloads the involved databases (fine for thousands of rows; measure
  in Stage 7). `DatabaseService.OnSchemaOrValuesChanged` is the hook for a cache.

**Next (2c):** the formula language in `Skalda.Core/Formulas`: lexer → Pratt parser → AST → evaluator
over `Value`, with Notion 2.0 syntax and the functions listed in ARCHITECTURE.md. Plug it in as
`DatabaseService.FormulaEngine` by default, with error messages that give positions. Tests for each.

### 2a — Storage foundation ✅ (2026-11-23)

**Added to `Skalda.Core`:**
- `Storage/Migrations`: schema v1 exactly as in ARCHITECTURE.md, tracked with `PRAGMA user_version`;
  a newer schema is refused.
- `Storage/Vault`: create / open / open-or-create, `vault.json`, WAL and `foreign_keys`. Pooling is off,
  so the folder can be moved after `Dispose`. `InTransaction` can nest, and any failure rolls back the
  whole transaction.
- `Storage/BlockStore`: reads, children, page content, subtree, breadcrumbs, favorites, sort-key helpers.
- `Ordering/FractionalIndex`: base-62 keys, `Between`, and `Sequence` (bulk keys for imports). Appends
  and prepends step one digit, so keys stay short.
- `Model/RichText`: spans and marks, plus mention / date / equation. JSON form is
  `[{t,marks:{b,i,u,s,code,color,bg,link},mention,date,eq}]`. Adjacent runs with equal marks are merged.
  Also `Model/Block`, `BlockTypes`, `PageMeta`.
- `Editing/Operations`:
  - `InsertBlock`
  - `RemoveBlock`: hard delete. Undo works through `SubtreeCapture`, which also keeps the pages, db_*
    and snapshots rows.
  - `InsertSubtree`, `UpdateBlock`
  - `MoveBlock`: rejects cycles and refreshes `page_id`.
  - `DeleteBlock` / `RestoreBlock` (trash), `SetPageMeta`
  - `Ops` factory helpers
- `Editing/Editor`: one transaction per gesture and Undo/Redo (depth 500, one editor per window). The
  history is cleared if it can no longer be replayed, for example after a purge.
- `Search/Indexer` and `SearchService`: FTS rows are keyed by the block's rowid. Queries use prefix
  matching and ignore diacritics, and the query builder is safe for any input. Ranking is bm25 with title
  weight 8. Also snippets, one hit per page, and search in the trash. The `links` table feeds
  `GetBacklinks`.
- `History/TrashService`: list, undoable restore (a page whose parent is gone goes to the root), purge,
  purge-older-than, empty.
- `History/SnapshotService`: gzip JSON. A snapshot is taken on a page's first edit in each session, then
  at most every 10 min. Restore is undoable, takes a "before-restore" snapshot first, and never deletes
  child pages.
- `Assets/AssetStore`: SHA-256 content addressing under `assets/ab/<hash>.<ext>`, deduplication, safe
  extensions. GC also scans trashed blocks and snapshot payloads.
- `Workspace`: facade that wires all services and raises a `Changed` event with the touched blocks and pages.

**Tests:** `dotnet test Skalda.sln` gave 75/75 green (Core 73, UI 2). Build: 0 warnings, 0 errors.

**Known limitations (to revisit):**
- "Turn into page" (content block ↔ page) is not supported by `UpdateBlock`. It needs its own op (Stage 4).
- Snapshot restore hard-deletes trashed sub-items inside the blocks it replaces. Undo brings them back.
- `Workspace` is single-threaded by design (UI thread).

**Next (2b):** the database engine on the existing `db_*` tables: property types and typed values,
two-way relations, rollups, filters (AND/OR trees), sorts, grouping, view config, templates, and
undoable row create/delete through operations. Tests for each.

## Stage 1 — Environment audit and skeleton ✅

**Environment found:** Windows 11 Pro x64 (10.0.26340), winget present. There was no .NET SDK and no
Visual Studio / Build Tools, and the project folder was empty.

**Installed:**
- .NET SDK 10.0.404, machine-wide via `winget install Microsoft.DotNet.SDK.10`
  (`C:\Program Files\dotnet`). A per-user copy is also in `%USERPROFILE%\.dotnet`, from Microsoft's
  `dotnet-install.ps1`, installed while the UAC prompt was pending.
- Visual Studio is not needed: Windows App SDK 2.7.0 and Windows SDK BuildTools come as NuGet packages
  and build with plain `dotnet build`.

> The shell PATH may not contain dotnet until a new terminal is opened. Use
> `$env:PATH = "C:\Program Files\dotnet;$env:PATH"` in an old one.

**Created:**
- `Skalda.sln` with `src/Skalda.Core`, `src/Skalda.UI.WinUI`, `tests/Skalda.Core.Tests`, `tests/Skalda.UI.Tests`
- `Directory.Build.props` and `Directory.Packages.props` (central package versions)
- WinUI 3 app: unpackaged and self-contained, Mica backdrop, custom title bar, original generated icon
  (`tools/make-icon.ps1`), crash log to `%LOCALAPPDATA%\Skalda\logs`
- `Skalda.Core.Storage.SqliteCapabilities`: runtime probe for FTS5, WAL and JSON1. The window shows its result.
- `ARCHITECTURE.md`: layers, vault layout, full DB schema, key mechanisms

**Build:** `dotnet build Skalda.sln` gave 0 warnings and 0 errors.

**Tests:** `dotnet test Skalda.sln` gave 6/6 green.
- Core (4): Core has no Windows/WinUI references; Core TFM is plain `net10.0`; SQLite has FTS5+WAL+JSON1;
  FTS5 unicode/diacritics/prefix matching (Cyrillic, accented Latin)
- UI (2, FlaUI driving the real `Skalda.exe`): the window launches with title "Skalda" and storage
  "ready · FTS5 on"; maximize/restore works

**Next (Stage 2):** in `Skalda.Core`, add the migration runner and schema v1, the vault open/create
code, block repository with fractional indexing, rich-text model, operations and Undo/Redo, trash,
snapshots, asset store, FTS indexer and search, and backlinks. Then the database engine: property
types, values, filters, sorts, grouping, relations, rollups and the formula language. Tests for
each piece.
