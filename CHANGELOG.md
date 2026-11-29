# Changelog

All notable changes to Kerno. The format follows [Keep a Changelog](https://keepachangelog.com/);
versions follow [Semantic Versioning](https://semver.org/) (pre-releases are `-pre-alpha.N`, then `-alpha.N`).

Kerno is developed with the help of AI. It is public alpha software: keep backups of your notes.

## [0.7.0-alpha.1] - 2026-11-29

*First Public Alpha — Developed with AI assistance.*

### Performance
- **Instant tab switching (`MainWindow.PageHost.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`):** Replaced `TabView.TabItemTemplate`'s full `PageView` teardown/rebuild on every tab click with an LRU pool (`PageHost`, up to 12 cached `PageView` instances) that toggles visibility in 1 frame without firing `Loaded`/`Unloaded`, `ItemsRepeater` reconstruction, or `DatabaseView` rebuilds; evicted/closed views cleanly unhook `Tab = null`.
- **Eliminated `LayoutUpdated` storms (`MainWindow.Surface.cs`):** Replaced global `PageTabs.LayoutUpdated` shadow/geometry queuing with targeted `SizeChanged` and tab collection/selection updates.
- **LRU decoded cover cache & bounded decode size (`Helpers/CoverPaint.cs`, `PageView.xaml.cs`):** Added a 24-entry LRU `BitmapImage` cache keyed by `(path, decodeWidth, mtime)` and capped `PageView` cover decoding to `decodeWidth: 1280` so 4K covers never load raw 4K bitmaps on every switch.
- **Memoized OKLCH / WCAG contrast engine & `O(1)` sidebar active sync (`AdaptiveContrastEngine.cs`, `SidebarViewModel.cs`):** Added bounded memoization caches for `SelectBestInk` and `AdaptAccentForContrast`, and replaced `O(N)` full-tree iteration in `SidebarViewModel.UpdateActive()` with `O(1)` old/new node updates.
- **Memory leak verification (`PerfProbe.TabSwitchAndMemoryLeakCheck`):** Added 100-switch VM timing (`0.001 ms/switch`) and 60-cycle open/close weak-reference leak verification (`0/40` closed tabs retained).

### Legal, Privacy & Release Hygiene
- **Licensing & notices (`LICENSE`, `THIRD-PARTY-NOTICES.md`):** Added root MIT `LICENSE` and complete `THIRD-PARTY-NOTICES.md` covering all direct and transitive NuGet dependencies, Windows App SDK runtime, test-only packages, and original/procedural assets.
- **Deterministic Release builds (`Directory.Build.props`):** Added `ContinuousIntegrationBuild=true` and `PathMap` for Release builds so compiled binaries and PDBs contain zero local machine paths.
- **Public Alpha documentation (`README.md`):** Updated with system requirements, Installer & Portable instructions, Public Alpha & AI-assisted development disclosures, and links to `LICENSE` and `THIRD-PARTY-NOTICES.md`.

## [0.6.5] - 2026-11-26

*Developed with AI assistance.*

### Fixed
- **Tab title visibility for short titles (`MainWindow.TabScroll.cs`, `MainWindow.Surface.cs`, `MainWindow.xaml.cs`):** Replaced the self-locking `item.ActualWidth <= 92` check with strip-budget overflow detection (`_isTabStripCompact` triggered only when allocated width per tab drops below `96 DIP`), raised comfortable minimum width to `104 DIP` when free space exists, preserved natural `SizeToContent` growth up to `210 DIP` with `68 DIP` compaction strictly reserved for overflow, and wired live title/size updates across tab renames and container binding.
- **Uncolored coverless active tab isolation (`MainWindow.Surface.cs`, `MainWindow.TabCover.cs`, `MainWindow.xaml.cs`):** Synchronized `TabViewItem` `Loaded`, `Unloaded`, and `DataContextChanged` cleanup to purge recycled `KernoTabCover` layers and `_coverPathFills` entries deterministically, populated `TabViewItemHeaderBackground*` into container `ThemeDictionaries`, and painted uncovered active `TabContainer.Background` + `SelectedBackgroundPath.Fill` identically with opaque `PageSurface.Active` so neither Zen green gradients nor adjacent covers can bleed into plain active tabs (`ΔRGB <= 1` vs `ContentSheet`).
- **Left `ShellOuterGap` shadow bleed (`MainWindow.Surface.cs`, `MainWindow.xaml`, `AdaptiveContrastEngine.cs`):** Clipped `ShadowReceiver.Clip` strictly to `X >= 0` (`Rect(0, 56, ...)`), replaced omnidirectional `48 DIP` dark blur with a delicate downward-only key shadow (`OffsetY = 2`, `Blur <= 6`, `Opacity <= 0.12` Dark / `0.05` Light), and added a subtle `1 DIP` adaptive perimeter rim (`SheetRimHost` / `SheetRimPath` via `AdaptiveContrastEngine.ComputeSheetBorderStroke`) notched cleanly under the active tab for seamless `0 px` continuity.
- **"Add icon" / "Add cover" contrast on Dark, Light & colored pages (`PageView.xaml`, `PageView.xaml.cs`, `ThemeResolver.cs`, `Toolbar.cs`, `AdaptiveContrastEngine.cs`):** Removed hardcoded XAML `{ThemeResource TextFillColorSecondaryBrush}` from `AddIconButton` and `AddCoverButton`, introduced `AdaptiveContrastEngine.ComputeHeaderActionControlPalette` (muted secondary ink >= `4.5:1` at rest rising to full `>= 7.0:1` primary contrast on hover/focus), and synchronized inner icon/text foregrounds cleanly across theme and background updates.

### Added
- **Unit & UI regression coverage:** Expanded `AdaptiveContrastEngineTests`, `UiPolishRegressionTests`, `TabCoverRenderingUiTests`, `WorkspaceCornerAndTabFlushUiTests`, and added `V065PolishUiTests` covering short tab titles (`kzkz`), active plain tab pixel match under green Zen gradients/recycled closed covers, `ShellOuterGap` shadow-free backdrop uniformity, and `AddIconButton`/`AddCoverButton` Dark/Light/colored contrast.

## [0.6.4] - 2026-11-26

*Developed with AI assistance.*

### Added
- **WCAG AA & OKLCH adaptive contrast engine (`AdaptiveContrastEngine`):** Added Porter-Duff surface compositing, `SelectBestInk`, hue-preserving OKLCH lightness adaptation (`AdaptAccentForContrast` enforcing `>= 4.5:1` text and `>= 3.0:1` UI contrast), `ComputeActiveNoScrimTabStyle`, and `ComputeScrollbarThumb`, wired into rich text (`RichTextBridge` with canonical token preservation), blocks (`Bind`, `BlockView`), database chips (`DbUi`), active cover tabs, and Settings controls without mutating stored page/block data.
- **Fluent 2 edge-proximity overlay scrollbar (`Helpers/OverlayScrollBar.cs`, `App.xaml`):** Added a zero-footprint (`0 DIP` layout width, `Margin="-16,0,0,0"`) implicit `ScrollBar` without arrows or permanent track (`4 DIP -> 6 DIP` pill thumb), resting at `Opacity = 0` and revealing immediately when approaching within `28 DIP` of the right/bottom viewport edge or during active scroll, with contrast-adaptive thumb brushes.
- **Reusable HSV/HEX/RGB custom color picker (`Views/CustomColorPicker.cs`) & 12-language strings:** Built a native WinUI 3 custom color picker featuring a 2D saturation/value spectrum, hue bar, live `#RRGGBB` input, and `R`/`G`/`B` numeric fields (`0..255`), embedded into both `PageColorPicker` and `CoverPicker`, plus 8 localized keys (`color.hex`, `color.rgbR`, `color.rgbG`, `color.rgbB`, `color.hue`, `color.spectrum`, `cover.custom`, `cover.previewSwatch`) across all 12 supported languages.

### Changed
- **Unified shell outer gap (`CoverGeometry.ShellOuterGap = 8 DIP`):** Standardized bottom, right, left, and top gaps around `ContentSheet`, `TitleRightPlate`, `SidebarTogglePlate`, `SidebarFooterCard`, and `Sidebar` to `8 DIP`, raised `TitleBarHeight` / `KernoTitleBarHeight` to `60 DIP` (`8 + 44 + 8`), `TabReach` / `TabViewItemMinHeight` to `52 DIP`, and `CollapsedRailWidth` to `52 DIP` (`8 + 44`), stretched expanded `SidebarTogglePlate` symmetrically across the sidebar width, and updated `LayoutOverlapUiTests`.
- **Timerless cursor-bounds hover across the app (`GEMINI.md`, `BlockView`, `PageEditorView`, `PageView`):** Established zero-timer cursor-bounds hover as a project standard; removed `DispatcherQueueTimer` delays (`_gutterHideTimer`) in `BlockView`, added a continuous Row-0 hit-test surface (`RowHitSurface`), and enforced single-row `+` / `⋮⋮` visibility tracking in `PageEditorView`. Hid `PageActionsPlate` at rest so it reveals only when hovering the visible cover window (or top header zone without cover) or active Flyouts, centered vertically on the visible cover and horizontally under `WindowMaximizeButton` (`□`).
- **Curated Light/Dark page & cover palettes (`PageColors`, `CoverTone`, `CoverPicker`, `PageTabViewModel`):** Reordered `CoverPicker` with Colors first (`CoverTab_colors`) before Gradients (`CoverTab_gradients`), softened the 16 `CoverColors` and 16 `CoverGradients.All` presets, raised Dark theme `PageColors` lightness/chroma (`L = 0.305` / `0.265`, `C <= 0.058`) for clear color separation, and added `color:#RRGGBB` custom cover persistence.
- **Transparency clarity, softened shadows & animated sidebar (`MainWindow.Appearance.cs`, `MainWindow.Surface.cs`, `MainWindow.Sidebar.cs`):** Balanced acrylic tint/luminosity and Zen gradient blending to eliminate muddy gray wash in transparent mode while keeping solid fallback instant in `DisableTransparency`, softened `ShadowSpecs`/`TabShadowSpecs`, and animated sidebar expand/collapse smoothly via `CompositionTarget.Rendering` easing and anchored tree crossfade.
- **Full Zen theme synchronization in Settings (`Views/SettingsView.xaml.cs`):** Dynamically synced Settings navigation selection pills, right-hand panel backdrop, elevated cards (`StorageStatusCard`, `AnimationPreview`), borders, toggles, sliders, accent buttons, and text foregrounds with the active Zen palette.

### Fixed
- **`+` block insert popup light-dismiss (`PageEditorView`):** Enabled `PickerPopup.IsLightDismissEnabled="True"`, wired `PickerPopup.Closed` to `PageEditorViewModel.DismissPickers()`, and added root/title-bar outside-bounds `PointerPressed` dismissal so clicking anywhere outside closes the menu immediately.
- **Tab strip uniform uncolored gray, strip removal & no-scrim active tabs (`MainWindow.TabCover.cs`, `MainWindow.xaml`, `PageTabViewModel`):** Cleared stale local `Panel.BackgroundProperty` on tab deselection so uncolored inactive tabs match identically, removed `TabColorStrip`, prioritized `CoverImagePath` before `Cover` for immediate live tab updates, and removed dark scrim dimming on active solid/gradient cover tabs.

## [0.6.3] - 2026-11-26

*Developed with AI assistance.*

### Fixed
- **Sidebar footer glare elimination (`ΔRGB <= 1`):** Replaced semi-transparent chrome fill on `SidebarFooterCard`, `SidebarTogglePlate`, and top header pills with opaque (`Alpha = 255`) `SolidColorBrush` surfaces (`KernoShellPlateBackground` for static Light/Dark themes and `OpaquePlateForRegion` in gradient/Zen palettes), stripped residual reveal/elevation border brushes in `ThemeResolver.RestoreThemedSurface` and `Toolbar.Subtle` (`Shell`), and clipped `WorkArea`'s `ShadowReceiver` so `ContentSheet` `DropShadow` never bleeds across `Splitter` onto `SidebarFooterCard` near `SettingsButton`.
- **Top-left header pill alignment:** Adjusted `KernoTitleBarHeight` / `TitleBarHeight` to `56 DIP` (`CoverGeometry.TabReach` `40 -> 48 DIP`, `TabViewItemMinHeight = 48`) so `SidebarTogglePlate` sits with symmetric `8 DIP` top and left outer margins (`8,8,0,0` expanded, centered in collapsed top rail) matching the `44 DIP` pill grid.
- **Zero-step flush leftmost tab spine (`ΔX = 0`):** Removed the `1 DIP` border inset on `_sheet`, `TabViewItemBorderThickness`, and `TabViewSelectedItemBorderThickness`, tightened `FlushTabStripStart` to `<= 0.1`, updated `PlaceTabPaper` and `TabCoverFrame` coordinates, and added `h:CardGrid` peers to `CoverArea` and `ContentSheet` in `Views/PageView.xaml` so Tab 0 aligns flush (`<= 0.5 DIP`) with both the cover and page sheet across active/inactive and covered/uncovered states.

### Added
- **Unified right header button pill (`TitleRightPlate`):** Wrapped `Undo`, `Redo`, `WindowMinimizeButton`, `WindowMaximizeButton`, and `WindowCloseButton` in `TitleRightPlate` (`CardGrid`) matching `SidebarTogglePlate` (`44 DIP` height, `CornerRadius="8"`, `Padding="4"`, `0,8,0,0` top margin aligned with `8 DIP` right inset, centered `36×36 DIP` slots, `PageActionsPlate` centered beneath `WindowMaximizeButton`), added `shell.rightPlate` localization across all 12 languages, and preserved window dragging and Windows 11 Snap Layouts via `InputNonClientPointerSource`.
- **Pixel & layout regression coverage:** Expanded `SidebarFooterCardUiTests`, `WorkspaceCornerAndTabFlushUiTests`, `UiPolishRegressionTests`, `AlphaPolishUiTests`, and `WorkspaceGeometrySymmetryUiTests` to verify `ΔRGB <= 1` surface uniformity in Light/Dark expanded & collapsed states, `8 DIP` symmetric outer margins and slot geometry, and `<= 0.5 DIP` flush alignment across `Tab 0`, `CoverArea`, and `ContentSheet`.

## [0.6.2] - 2026-11-26

Complete Light theme & live contrast synchronization, full-strip Zen color scheme across top tabs and window controls, redesigned sidebar search button paired with the sidebar toggle, vertical scrollable cover/page action bar aligned strictly beneath `□`, exact collapsed-rail centering without plate glow, `4/8/12 DIP` spacing audit, and inline password-error validation inside account-unlock dialogs.

### Added
- **WCAG AA adaptive surface & control palettes (`Wcag`, `ThemeResolver`, `AdaptiveContrastTests`).** Added luminance/compositing helpers (`Wcag.CompositeOver`, `Wcag.BestTextColor`, `Wcag.ComputeAdaptivePalette`, `AdaptiveControlPalette`) enforcing `>= 4.5:1` text/placeholder contrast and `>= 3.0:1` UI icon/border contrast across colored tabs, page backgrounds, covers, Zen gradients, Settings navigation, caption buttons, and overlays.
- **In-place PIN verification (`IIdentityService.VerifyPin`, `ProfilePasswordAuthTests`).** Added `VerifyPin(profileId, pin)` and `PromptPinAsync` validation delegates so switching to a password-protected profile validates the password before closing the dialog.
- **UI & contrast verification (`ThemeContrastUiTests`, `AccountSwitcherUiTests`, `CoverHeaderContinuityUiTests`, 12-language localization).** Added `id.pinEnter`, `id.err.WrongPassword`, and `shell.topPlate` across all 12 supported language dictionaries and new end-to-end contrast, Zen top-bar, wrong-password dialog, and vertical scroll alignment UI tests.

### Changed
- **Zen theme across the entire top strip (`MainWindow.Appearance.cs`, `MainWindow.Surface.cs`, `MainWindow.TitleBar.cs`).** Extended active Zen gradient and backdrop across Row 0 behind tabs, `+`, `Undo`/`Redo`, and `—`/`□`/`×` caption controls (no neutral veil in `GradientZone.Frame`), adapting left/center/right chrome and inactive tab foregrounds dynamically to underlying gradient stops.
- **Redesigned sidebar search button (`MainWindow.xaml`, `MainWindow.Sidebar.cs`, `MainWindow.TitleBar.cs`).** Replaced the pseudo-input search box with a unified `36×36 DIP` `Toolbar.Kind="Shell"` `SidebarSearchButton` (`Ctrl+P` tooltip) paired with `SidebarToggleButton` inside `SidebarTogglePlate` (`8 DIP` gap horizontally when expanded, stacked vertically in the `56 DIP` rail when collapsed) and registered as an interactive title-bar control.
- **Vertical scrollable cover/page action bar (`PageView.xaml`, `PageView.xaml.cs`, `ShellGrid.cs`).** Moved `PageActionsGrid`/`PageActionsPlate` into `Scroller` (`SheetHost`), converted it into a `44×204` vertical control bar aligned horizontally under `WindowMaximizeButton` (`□`) and centered vertically on the `220 DIP` cover window (or pinned top-right with header clearance on coverless pages), so actions scroll naturally upward with page content.
- **Exact collapsed rail symmetry & matte sidebar plates (`MainWindow.xaml`, `MainWindow.Sidebar.cs`, `Toolbar.cs`, `App.xaml`).** Centered `SidebarTogglePlate` (`Width=44` inside the `56 DIP` rail) and `FooterCard` symmetrically (`<= 1 DIP` left/right delta) with matte `BorderThickness="0"` styling and transparent `ControlElevationBorderBrush`, plus `4/8/12 DIP` spacing alignment across sidebar, tree, header, Settings, and dialogs.

### Fixed
- **Light ↔ Dark theme synchronization & frozen startup colors (`App.xaml`, `ThemeResolver`, `SettingsView`, `PageView`, `BlockView`, `DbUi`, `AccountSwitcher`, `AccountsPanel`, `ProfileEditorView`, `AvatarView`, `EmojiPicker`, `PageColorPicker`, `PhotoCropDialog`).** Replaced frozen startup `Application.Current.Resources` lookups with live theme token resolution (`ThemeResolver`), added explicit `TextFillColor*` tokens in `App.xaml` for both themes, refreshed `SettingsView` (`SectionTitle`, controls, `NavPane`) on `SyncThemeVisuals()`, recolored `RichEditBox` TOM plain runs and placeholders, and fixed `PageActionsPlate` scrim sticking after Light → Dark switches.
- **WinUI `ResourceDictionary` brush-sharing `COMException (0x800F0902)` on theme/preset changes.** Cloned per-key `SolidColorBrush` instances across `ThemeResolver`, `Toolbar`, `MainWindow.Surface`, `MainWindow.TabCover`, `MainWindow.TitleBar`, `PageView`, `BlockView`, `SettingsView`, `AccountSwitcher`, and `MainWindow` search resources while keeping `TabViewItemHeaderBackgroundSelected` on `PageSurface.Active`.
- **Inline wrong-password error in `DialogService.PromptPinAsync`.** Wrong passwords now keep the `ContentDialog` open, display `PinErrorText` in critical red with a red `PinBox` border, clear the input, refocus `PinBox` (and guard async `PasswordChanged` against empty strings + invalidate UIA peers), and clear the error only when new typing begins.

## [0.6.1] - 2026-11-26

UI/UX craft polish release: continuous full-height paper texture, rock-solid `+` block insert hover across text-to-gutter transitions, right-grid `×` alignment with custom vector `PathIcon` window caption buttons, unified Page Appearance flyout, compacted sidebar tree spacing and even footer distribution, 68 DIP minimum tabs with wheel scroll and zero bottom seam, and borderless adaptive breadcrumbs without trailing separators.

### Added
- **Custom vector window caption buttons (`win-minimize`, `win-maximize`, `win-restore`, `win-close`).** Generated `16×16` (`1.5 px` stroke) caption glyphs via `tools/make-icons.py` → `IconData.g.cs` inside `36×36 DIP` `Toolbar.Kind="Shell"` caption buttons registered with `InputNonClientPointerSource` (`Minimize`, `Maximize`, `Close`), supporting native tooltips, red Close hover/press feedback, and live maximize/restore glyph updates.
- **Unified `UiPolishRegressionTests` & 12-language localization.** Added 9 new localized strings (`win.*`, `page.appearance*`, `cover.*`) across all 12 supported languages and 7 regression tests in `tests/Kerno.UI.Tests/UiPolishRegressionTests.cs`.

### Changed
- **Continuous full-height paper texture (`PaperLayer`, `PageView`).** Paper tile coverage now spans 100% of the viewport and full scrollable `ContentSheet` height via dynamic `MinHeight`, `EnsureCoverage(...)`, incremental row appending on long pages, and `AutomationProperties` telemetry on `PageScroller`.
- **Stable `+` / `⋮⋮` block handle hover (`BlockView`).** Unified the left gutter padding and block body under one continuous transparent hit-test surface (`Background="Transparent"`) with a `150 ms` hide delay (`DispatcherQueueTimer`) and explicit locks while hovering handles, focusing handles, or holding insert menus open.
- **Strict right-grid alignment (`ShellGrid`, `MainWindow`, `PageView`).** Synchronized `36×36 DIP` slots and `4 DIP` spacing across Undo/Redo/Min/Max/Close and page actions so `PageMenuButton` (`⋯`) aligns flush with `WindowCloseButton` (`×`), including dynamic `RootGrid`-space measurement under 16K `UiZoom` (`AlignToShellGrid`, `FindRootGrid`) and collapsible `0`-comment count padding on `PageCommentsButton`.
- **Unified Page Appearance flyout (`PageColorPicker`, `CoverPicker`, `PageView`).** Merged page background swatches, custom hex color, and cover controls (colors/patterns/gradients/upload/reposition/remove) into the top-bar appearance button (`PageColorButton`) and removed the redundant floating `CoverActions` overlay plate.
- **Compact sidebar density (`MainWindow`, `Bind`).** Tightened tree (`28 DIP` grid + `0,1,0,1` item padding) and `Favorites` (`28 DIP`) row heights, widened spacing above `Workspace` (`Margin="12,10,4,4"`), and switched the open footer (`FooterIcons`) to equal `1*` columns across the full card width.
- **Compact 68 DIP tabs, wheel scroll & zero bottom gap (`MainWindow.TabScroll.cs`, `MainWindow.Surface.cs`, `MainWindow.xaml`).** Shrunk tab minimum width to `68 DIP` (adaptive `MaxWidth` in `[68, 210]`), hides `TabTitleText` below `92 DIP` while preserving full `ToolTip`, keeps `CloseButton` clear at `24×24 DIP`, removes custom and built-in scroll arrows/containers (`ScrollDecreaseButtonContainer`, `ScrollIncreaseButtonContainer`) and the `1 px` bottom border seam, adds horizontal pointer-wheel scrolling plus `Ctrl+PageUp`/`Ctrl+PageDown`, and guards `FlushTabStripStart` when horizontally scrolled.
- **Borderless adaptive breadcrumbs (`PageView`, `PageTabViewModel`, `Toolbar`).** Removed the heavy `BreadcrumbPlate` frame and trailing `/` separator (`ShowSeparator` strictly between ancestors), replaced text separators with subtle `10×10` chevrons (`chevron-right`), and dynamically adapt breadcrumb typography/scrim contrast over page covers (`CoverToneAnalyzer`, `TabCoverStyles`).

### Fixed
- **16K `UiZoom = 4.0` right-padding overflow (`15360x8640@100`).** `AlignToShellGrid` now measures relative to `RootGrid` instead of unscaled `XamlRoot`, preventing `Padding.Right` feedback loops under `ScaleTransform` magnification.
- **Tab horizontal scroll fight with first-tab flush offset.** `FlushTabStripStart` no longer shifts `TabListView.Margin.Left` when `HorizontalOffset > 0.5`.

## [0.6.0-alpha.1] - 2026-11-25

Hybrid storage subsystem (`IWorkspaceStorageProvider`: chunk-indexed local disk + SMB/Samba network share with offline cache) and standalone database import/export with interactive column mapping and table attachment packaging.

### Added
- **Universal storage abstraction (`IWorkspaceStorageProvider`).** Extracted workspace storage in `Kerno.Core` with full v4+ SQLite and `ProfileVaultRouter` per-profile isolation.
- **Asset chunk indexing (`AssetChunker`).** Local `/assets` files now generate atomic `<hash>.chunks.json` manifests (256 KiB fixed chunks with per-chunk SHA-256 checksums) and backfill on workspace open, preparing for P2P file block distribution.
- **SMB / Samba / NAS storage (`SmbNetworkStorageProvider`).** Supports UNC paths (`\\server\share\vault`), mapped drives (`Z:\`), and DFS paths while keeping SQLite WAL strictly inside `%LOCALAPPDATA%\Kerno\SmbCache\<vault_hash>`. Coordinates concurrent access via `.kerno.lock` (30 s TTL + heartbeat), atomic `PRAGMA wal_checkpoint(TRUNCATE)` snapshot transfer, incremental `/assets` synchronization, Win32 Windows session / Credential Manager authentication (`WindowsSmbConnector`), non-blocking `OfflineCache` fallback & auto-reconnect, conflict preservation, and an unobtrusive SMB status indicator (`SmbStatusBadge`).
- **Storage & Migration Wizard (`StorageWizardView`).** Added to Settings → Storage & Backups to create SMB vaults, connect to existing shares, probe R/W permissions, or migrate workspaces between local disk and SMB with copy progress.
- **Standalone database transfer (`DatabaseTransferService`).** Export and import individual databases across `.kernodb.zip`, Notion `.zip` (CSV + Markdown cards + files), CSV (UTF-8 with BOM), JSON, and Excel (`.xlsx` via MIT `ClosedXML`), wired into database header `⋯`, database page `⋯`, `New → Database → Import database…`, and Settings → Storage.
- **Interactive column mapping & table attachment policy.** `DatabaseImportMappingView` auto-detects and lets users remap column names and types (including `Relation` target selection and `Files`), reuses `ZipLimits` zip-bomb caps and `AttachmentSafety` executable attachment protection, packages `/files/<RecordId>_<Title>/...` relative links with SHA-256 `/assets` deduplication, and strictly restricts table attachment transfer to local storage vaults (enforced in Core, ViewModels, and disabled UI checkbox on SMB vaults).
- **12-language localization & tests.** Translated all 76 new UI strings across all 12 supported languages and added test coverage in `StorageProviderTests`, `DatabaseTransferTests`, `StorageAndTransferTests`, and `StorageAndTransferUiTests`.

## [0.5.1-alpha.1] - 2026-11-25

Visual craft polish: natural Fluent 2 lighting, pixel-identical active-tab/page seam (`ΔRGB <= 1`), full-height covers with scrim plates, square left sheet corner, centred rail, floppy Save & icon cover buttons, unified 160 ms GPU overlay motion, and root `GEMINI.md`.

### Added
- **Project rules (`GEMINI.md`).** Added root `GEMINI.md` documenting the `.NET 10 LTS` + `Windows App SDK 2.7.0` stack, strict layering, clean-room licensing, UI/icon/motion/localization standards, and Release verification gate.

### Changed
- **Natural light & pixel-identical active-tab/page seam (`ΔRGB <= 1`).** Tabs and the sidebar lost their chalky outline and active-tab darkening: the keyboard focus ring is one quiet 1.5 DIP line; tabs have no outline — a subtle 1 DIP highlight (2 DIP `TabHighlightHeight`) along their top and, for the active one, a soft dark contact shadow; `TabViewItemHeaderBackground` is transparent and `SelectedBackgroundPath` (`x:Load="False"`) is hooked lazily so inactive-born tabs adopt the active surface and cover seamlessly; smooth active `Color`/`Gradient` covers skip forced scrims (`textured: false`) and fade `ScrimBrush` to zero at top/bottom seams; `PageView` isolates `TopBarPaper` from `CoverArea` and clips sheet paper to `PaperClipHost` (`12 px` top corners) when covered; and every sidebar plate is a matte surface (white 4.5 % dark / black 3.5 % light) with dynamic runtime Light/Dark theme synchronization (`PageSurface.ThemeBrush`).
- **The cover runs up to the tab.** A page's cover starts at the very top of the sheet, behind the top bar, and the active tab shows
  exactly the piece of it that lies above the page (same gradient line, same picture at the same scale and position): tab, top bar
  and cover are one surface with no band and no seam. The breadcrumbs and the page actions sit on rounded plates — a dense neutral
  scrim over a cover (AA on any picture), the sidebar's quiet plate otherwise.
- **Square top-left corner.** The sheet's top-left corner is square whichever tab is active, so the first tab and the sheet share one
  straight left edge (the page inside follows: no rounded notch).
- **Save button & Shell grid.** The "✓ Saved" text is gone: a floppy icon sits between History and ⋯ (a check when everything is saved, three pulsing dots while saving, a dot for unsaved changes, an exclamation mark when saving failed), with `PageCommentsButton` using `Toolbar.Kind="ShellPill"` so all five actions align cleanly to `36 DIP` `ShellGrid` height.
- **Tab scrolling.** One ◂ ▸ pair right of the tabs, before +, shown only while the tabs overflow (the left arrow no longer sits over
  the sidebar button or keeps the first tab off the sheet's edge).
- **The collapsed sidebar is centred.** The rail is 56 DIP and the sidebar button (now on its own plate), the search magnifier and the
  footer column are centred on one axis, 6 DIP from each side; nothing of the tree shows in the rail.
- **Cover buttons are icons.** Change, upload, reposition (for uploaded pictures) and remove are 32 × 32 icons on one plate in the
  cover's corner, shown only while the pointer is over the cover (or a cover menu is open, or the keyboard is on them).
- **One fast tempo.** Settings, Trash, Search, dialogs, menus and pickers open with the start-up animation's curve and time (160 ms,
  fade + scale 0.97 → 1, on the GPU) and close in 120 ms (`Motion.ResetVisual` clears `Translation` cleanly); Settings is laid out in advance, so its first opening no longer stalls. Every transition follows the one animation speed setting (0× = instant).
- New tooltips and names in all 12 languages.

### Fixed
- Picking a tab with the mouse left the inactive veil on its cover (and took it off the previous tab).
- Live Light/Dark theme switching now updates sidebar group plates, `PageBackground`/`PageText`, and `_sheet.BorderBrush`.
## [0.5.0-alpha.1] - 2026-11-25

Covers on tabs, "continue where you left off", full Markdown import and export, and one plate under the sidebar's footer buttons.
(The task named this release 0.4.3-alpha.1 in one place and 0.5.0-alpha.1 in another; it is published as 0.5.0-alpha.1, which sorts
above every earlier tag — 0.4.0-alpha.1, 0.4.1-pre-alpha.6, 0.4.2-pre-alpha.7 — in SemVer 2.0.)

### Added
- **The cover on the page's tab.** A page's cover — gradient, colour, procedural pattern or uploaded picture — continues on its tab,
  clipped to the tab's rounded corners: gradients and colours as the same brush, patterns and pictures as a picture that fills the tab
  and follows the cover's vertical position. The active tab shows it at full strength (raised with the sheet); inactive tabs keep it
  visible under a soft veil in the chrome's tone (30 %, 18 % under the pointer). The title and × always read at WCAG AA (4.5:1) or
  better: the cover's brightness is measured (a picture once per SHA-256), white or near-black text is chosen and a gentle scrim is
  added under the text where needed. Removing, changing or moving a cover updates the tab at once.
- **Continue where you left off** (Settings → General & Language, on by default): the open tabs in their order, the active tab, each
  page's scroll position, the block the caret was in, each database's view, the sidebar (expanded branches, width, collapsed) and the
  window (size, place, maximized — fitted to the monitors connected now) come back at the next start. The session is written 600 ms
  after every change (atomically, to `session.json` in each person's own settings folder), so a crash, a reboot or a forgotten window
  loses nothing; tabs of pages trashed since are skipped; the scroll position is applied only once the page is laid out (no jump back
  to the top). Off: the app starts on the first page only.
- **Markdown import** (`+`/`▾` next to "Workspace" → Import from Markdown, Settings → Storage, the page tree's "Import Markdown here…",
  or drag .md files and folders from Explorer onto the sidebar or the page): one or more `.md` files or a whole folder tree (sub-folders
  become pages, a note named like its folder or `index.md` / `README.md` is the folder's page). Reads YAML front matter (title, icon /
  emoji, tags, aliases, cover), headings, inline bold / italic / strikethrough / code / links, nested lists, to-dos, quotes, GitHub /
  Obsidian callouts (`> [!NOTE]`, `> [!TIP]`, `> [!WARNING]` …), code blocks with their language, dividers, GFM tables, `<details>`
  toggles (a `## ` summary becomes a toggle heading), equations, local pictures (`![](./img.png)` and `![[img.png]]`, copied into the
  vault once per SHA-256) and links between the notes (`[text](other.md)` and `[[Title]]` / `[[Title|label]]`), which become live
  page links. One undo step; rolled back if anything fails.
- **Markdown export**: "Export to Markdown (.md)" in the page's ⋯ menu and the tree menu — a single `.md`, or for a page with pictures
  or files a `.zip` / folder with the `.md` and an `assets/` folder (or a text-only `.md`); "Export section to Markdown…" (tree menu)
  and "Export workspace to Markdown…" (Settings → Storage) write a clean tree of folders and `.md` files: front matter, relative links
  between the files, every picture once in `assets/`, file names safe on Windows (no `<>:"/\|?*`, no CON/NUL/COM1…, no trailing
  dots). Callouts are written as GitHub callouts, toggles as `<details>`, tables as GFM tables, databases as a table with one card file
  per row (properties in its front matter).
- New strings in all 12 languages.

### Changed
- **Sidebar footer plate.** The avatar, Templates, Trash and Settings sit on one rounded plate with the same tokens as the tree's branch
  plates (8 DIP corners, card fill, 1 DIP stroke; follows light / dark, the palette and "no transparency"), 4 DIP padding. Its left
  edge is the line of the sidebar button, the search field and — now aligned to it too — the tree's plates. Collapsing the sidebar
  morphs it on the same spring as the buttons from a wide row plate into the rail's column plate (the rail is 54 DIP wide).

### Fixed
- The three timing-sensitive Settings UI tests (and the appearance tests that share their steps) now wait for a settled state instead
  of clicking an element as soon as it exists: categories are opened through the list's selection pattern, the language query is set
  in one step and the filtered list must read the same three times in a row, and the "Experimental" section and other markers must
  stop moving before they are used (`AppSession.WaitUntilStable`).
- The page tree's plates were 4 DIP right of the search field and the sidebar button.

## [0.4.0-alpha.1] - 2026-11-25

The first alpha: links between pages, a calmer and more precise shell, and springy motion everywhere. It also contains all of
0.4.2-pre-alpha.7 below (one title strip, the seamless tab, the rail sidebar, runnable code blocks, one icon set), which was never
published on its own.

### Added
- **Links between pages.** Type `[[` or `@` in any text block for a quick list of the workspace's pages (filtered as you type);
  choosing one inserts a page chip (the page's icon and title). **Link to page** (`/link`, the slash menu and the + menu) inserts a
  block that points to an existing page. **Copy link to page** (page tree context menu and the page's ⋯ menu) copies
  `kerno://page/<id>`; pasting such a link into a page turns it into a live mention. A plain click on a link opens the page in the
  current tab, Ctrl+click or a middle click opens it in a new tab. Renaming a page or changing its icon updates every link to it.
- **Backlinks** under the title: the pages that link to this one (through mentions and link-to-page blocks), folded by default.
- **Space before headings** (page ⋯ menu): Compact, Standard (default) or Spacious, saved with the page. H1 / H2 / H3 and toggle
  headings get 24 / 18 / 12 DIP more room above them (12 / 8 / 6 compact, 32 / 24 / 16 spacious) when another block precedes them;
  the first block of a page or list gets none.
- Notion API export and import of `link_to_page` blocks; Markdown and HTML export write them as links.
- New strings in all 12 languages.

### Changed
- **Active tab = the page, exactly.** The active tab, the sheet and the page share one brush (`ActivePageSurfaceBrush`); WinUI's
  inactive tint is no longer drawn over the active tab in its selected states, and with the paper effect on the tab carries the
  page's texture. The first tab is flush with the sheet's left edge; while it is active the sheet's top-left corner is square, so
  the tab and the sheet form one straight edge (any other active tab: the 8 DIP corner returns).
- **Right-hand grid.** Undo and Redo each take one caption-button-wide column right before Minimize / Maximize / Close, and the page
  actions below sit on the same columns (Palette under Undo, Comments under Redo, History under Minimize, ⋯ under Maximize).
- **No repeated title.** A root page has no breadcrumbs; a nested page shows only the path to its ancestors (`Parent /`), clickable.
- **Sidebar footer:** the separate "Not signed in / Click to sign in" line is gone. The avatar is one of four equal 36×36 buttons —
  Profile, Templates, Trash, Settings — in one row on the left line of the sidebar button and the search field (a column on the
  same line in the rail). The sign-in status moved into the account switcher.
- **"Add icon" / "Add cover"** stay hidden until the pointer is over the page header (or the keyboard reaches them), then fade in.
- **"Pages" is now "Workspace"** in the sidebar (and in the welcome page text for new vaults).
- **Code blocks:** Copy and Run are icon buttons (outline icons, translated tooltips and names); Copy shows a check mark.
- **Motion:** moves and pop-ins are damped springs (damping 0.8, about 0.25 s to settle, scaled by the animation speed, instant at
  0×) on XAML transforms, so clicks always land where things are drawn. New animations: tabs grow in and shrink out, the settings,
  search and trash overlays fade and pop, the sheet glides when the sidebar opens or closes, the four footer buttons glide between
  row and column, tree branches slide open, toggles fade closed, the code output panel and the block handles fade, the backlinks
  list rises in, the database view pill and settings categories move on springs.
- The page chooser dialog has a filter box for long lists.
- Vault schema v4 (a `heading_spacing` column; older Kerno versions cannot open a v4 vault).

## [0.4.2-pre-alpha.7] - 2026-11-24 (not published separately; included in 0.4.0-alpha.1)

One title strip like Edge or the Windows 11 File Explorer, a seamless active tab on a deeper floating sheet, a cleaner sidebar
that folds into a rail, Copy and Run on code blocks, and one icon style everywhere.

### Added
- **Run code blocks** (only on an explicit click): a split *Run* button with *Run here* (output panel under the block: stdout,
  stderr in red, exit code, time in ms, Stop, Clear, collapse) and *Run in terminal* (Windows Terminal when installed, else a
  console window that stays open). PowerShell (prefers `pwsh`, scripts as UTF-8 with BOM, `-NoProfile -ExecutionPolicy Bypass`),
  CMD (`chcp 65001`), Bash (Git Bash or WSL, LF line ends), Python, Node.js and C# (`dotnet run` in a throw-away project);
  HTML and SVG open a preview in the browser; JSON, YAML, XML, Markdown, CSS and text have no Run button. The first run on a page
  asks for confirmation ("Remember for this page" until Kerno closes); a missing interpreter is named, never a crash.
- **Copy** on code blocks: the icon turns into a check mark for 1.5 s.
- **Row highlight under the pointer** in the editor (as in Notion): a soft rounded tint on the hovered block only, fading in and
  out with the animation speed.
- **Settings → Storage & Backups**: the storage diagnostics (SQLite version, FTS5) and an *Open database folder* button.
- `Themes/KernoSpacing.xaml`: the 4 DIP grid tokens of the shell (8 DIP gap around the sheet, 36 DIP shell buttons, 48 DIP strip).
- New strings in all 12 languages.

### Changed
- **One title strip (48 DIP)**: the sidebar button over the sidebar, then the tabs, +, a free drag area, Undo / Redo and the
  caption buttons on one line. The logo, the "Kerno" name and the vault name are gone. The whole strip drags the window,
  double-click maximizes and Snap Layouts work; the controls on it are pass-through regions computed in physical pixels.
- **Seamless active tab**: no line under the strip, no separators between tabs, no seam between the active tab and its page.
  Inactive tabs differ by colour only; the theme engine keeps them at least 5 % OKLCH lightness away from the page, even for a
  pure black page in the dark theme or a pure white one in the light theme.
- **Deeper elevation**: the sheet and its active tab cast a layered shadow (a key shadow 6 DIP down plus a wide ambient halo;
  deep in the dark theme, airy in the light one) and have a 1 DIP rim.
- **Sidebar**: no divider; resize it by dragging the 8 DIP gap along the sheet's left edge. Search (Ctrl+P) moved to the top of
  the sidebar. Closing the sidebar leaves a 52 DIP rail (search, avatar, Templates, Trash, Settings); the three footer icons glide
  from a row into a column and back.
- **One icon set**: every icon is an outline vector icon on a 16 DIP grid with a 1.5 DIP line (77 icons, generated by
  `tools/make-icons.py`), including menus, settings, dialogs and the database toolbar.

### Fixed
- **The pointer acting above where it is drawn.** Entrance animations moved the page, child blocks, settings pages and the sidebar
  with composition-only translations (and tree rows with implicit composition offsets, the sheet with a Z translation): XAML
  hit-tests at the layout position, so pixels and click areas could drift apart. Every interactive move is now a XAML
  translation transition (the hit area moves with the pixels), and the sheet no longer uses a Z translation.
- A crash at start-up in 0.4.2 development builds: one icon geometry was shared by several icons.
- The block gutter (+ and drag handle) did not appear while the pointer was over the text of a block, only over its edges.
- Switching people could fail: layout work queued by the old window ran after it had closed.

## [0.4.1-pre-alpha.6] - 2026-11-24

A tactile, calmer look: the page floats above the window like a sheet, the cover slides under the text as you scroll, a faint
paper texture, colours for pages and their tabs, and a switch that turns every transparency off.

### Added
- **Page colours**: eleven calm presets (warm paper, sand, peach, dusty rose, lavender, sky, ocean, mint, sage, lemon,
  graphite) or any colour, from a palette button in the page bar or the page menu. Colours adapt to the light and dark theme
  and keep text readable; the page's tabs show the colour (a soft tint when inactive, the page colour when active).
- **Paper effect** on the page (Settings → Appearance), a faint procedural texture of thick paper.
- **Turn off transparency completely** (Settings → Appearance): no window material or blur anywhere, solid sidebar, tabs,
  menus and dialogs; the theme and colour palette stay.

### Changed
- The work area is a raised sheet with Windows 11 corners, a soft shadow and a thin border.
- The cover stays behind and the page slides over it as you scroll; the page icon scrolls away with the page; the page bar
  stays at the top.
- An expanded board or page and its sub-pages share one rounded plate in the sidebar.
- The sidebar button is an outline side-panel icon that shows whether the sidebar is open.
- Drag handles are bigger (28×30) with six dots and the move cursor, without ever touching check boxes.

## [0.4.0-pre-alpha.5] - 2026-11-24

People, polish and speed: every person on the PC gets a vault of their own and switches from the sidebar, a full profile with
directory data, Notion-like saving without a Save button, smooth animations with a speed setting, and all 12 languages
complete.

### Added
- **Account switcher** on the sidebar profile card (Windows 11 Start-menu style): the person signed in with avatar, login,
  e-mail and job title, Edit profile, Sign out, the other profiles one click away (PIN asked when set), Create profile and
  Sign in to domain.
- **A vault per person**: each local profile and each domain user has an own folder (`Documents\Kerno\Users\CRB_sayo\Default`,
  `Users\local_<id>\Default`) with an own database, attachments, open tabs, language and theme. Switching writes everything,
  closes the database and opens the other person's vault. The existing vault is adopted by the first person who signs in,
  so nothing is lost; a folder opened by hand is remembered for that person.
- **Directory data** from Samba AD / Active Directory: full name, e-mail, job title, department, organization, phones,
  office and photo (used as the default avatar), cached so a domain profile opens without the domain controller, refreshed
  in the background.
- **Profile editor**: any emoji, an uploaded photo with a round crop (drag and zoom), the directory photo; name, display name,
  status, job, department, organization, e-mail, phones, messenger, website; for domain users a "Data from the domain" block
  with "Update from domain" and the groups.
- **Full emoji picker** (1,898 emoji in nine categories plus Recent, skin tones, search in all 12 languages and English),
  also for page icons and callouts.
- **Auto-save** like Notion: 350 ms after you stop typing, at least every 2 s while you type, and at once on tab, page or user
  switch, when the window is minimized or closed; a small "Saving… / Saved" indicator in the page bar.
- **Animations** on the composition layer: the database view pill glides between views, pages and settings categories fade in,
  menus and dialogs pop in, tree items glide, the sidebar slides in. Settings → Appearance → Experimental → Animations: on/off
  and five speeds (off, 0.5×, 1×, 1.5×, 2×) with a live preview; Windows "Animation effects" is respected.

### Changed
- Domain groups show only real directory groups; Windows logon tokens (NT AUTHORITY, BUILTIN, Everyone, console logon…) are
  folded under "Show Windows system tokens".
- All 12 languages are complete: about 330 strings that were still in English in ten languages are translated, and a test
  now fails on any English phrase left in another language.

### Changed (UI geometry)
- The database header adapts to its width instead of running under the view tabs: the search folds into a magnifier, the
  tools lose their labels, views that do not fit go into a "+N" menu (the selected one stays visible), the tools fold into
  one "…" menu, and in a narrow column they take a second line. Nothing overlaps, scrolls or gets cut off.
- Every toolbar control is exactly 32 DIPs high with one flat, rounded style; "New" keeps its accent colour at the same height.
- The sidebar is resizable from 210 to 420 DIPs (default 270, saved; double-click the edge to reset).
- The profile at the bottom of the sidebar is a two-line card: avatar with a domain/local badge, the name, and the short
  account id (`CRB\sayo` instead of a cut-off "Domain user CRB\…").
- Page tabs are 120–220 DIPs wide and show the full title in a tooltip; cut-off texts show a tooltip only when they really are cut off.

### Added (tables)
- Database tables have a drag handle column (drag a row onto another to move it) and a row selection column with
  "select all", a count, Delete and Clear selection.

### Fixed
- Two profile refreshes at the same moment could collide while writing the profiles file.
- The block gutter (+ and drag handle) no longer covers the to-do check box: the buttons were forced to 32 DIPs inside a 44 DIP column.
- The "Load more" icon in database lists was a broken character.

## [0.3.1-pre-alpha.4] - 2026-11-24

An audit release: crashes fixed, every error logged, readable themes, an opaque page, and databases, templates and examples that
can be created straight from the interface.

### Fixed
- **Crash or half-translated interface when switching languages (RU → EN → DE).** The Accounts page re-added elements that still
  belonged to its old layout; the exception escaped from the language switch. The settings menu now changes language at once, as
  does the tab close button. A failing view can no longer interrupt a language switch.
- **Crash when signing in to a domain.** LDAP errors were not caught and the profile list was changed from a worker thread. Every
  directory call now runs in the background with a 20-second limit; an unreachable or missing domain shows a clear message (and
  you can type the domain controller's name), the app never closes.
- **"Create profile" seemed to do nothing.** It now opens a form (name, nickname, avatar, optional PIN), creates the key pair, signs
  you in and shows your name and avatar in the sidebar.
- **White text on a white background in the light theme** (page title while typing, some menus when Windows uses the dark theme).
- **The color gradient looked switched off in the dark theme**; it now keeps the colors visible inside the dark lightness band.
- The page area did not reach the bottom of the window.

### Added
- **Error log**: `%LOCALAPPDATA%\Kerno\logs\kerno-YYYY-MM-DD.log` (rolls over at 10 MB, kept 14 days) with version, OS, language and
  theme; unexpected errors are shown in the window instead of closing it. Settings ▸ About: *Open logs folder*, *Copy last error*.
- **Cover picker**: 16 gradients, 16 colors, 6 patterns, image upload with *Reposition* and *Remove*.
- **Databases from the interface**: sidebar menu (page, database as table/board/calendar/gallery/list/timeline, template), one-click
  choices on a new empty page, inline board/calendar/list/gallery/timeline in the `/` menu. Views get a Windows 11 style indicator.
- **Template gallery**: task tracker, content calendar, knowledge base, meeting notes, project tracker, to-dos & habits.
- **Kerno examples**: welcome page, a task tracker database in seven views and a monthly calendar; created in every new
  workspace and available from Settings ▸ General ▸ *Add example pages*.
- *Reset appearance to defaults*; materials, transparency, intensity and grain moved to an *Experimental* section.

### Changed
- Transparency (Mica, Acrylic, gradient) is used only for the title bar, sidebar, tab strip, settings menu and menus; the page and
  the settings content are always opaque. The active tab is opaque, inactive tabs are translucent.
- One search box: the sidebar search button is removed (use Ctrl+P / the title bar).
- The page header: breadcrumbs and page actions sit above the cover; the page icon overlaps the cover by half.
- The settings window keeps one size; all sliders have the same width with their value on the right.

### Known limitations
- Domain sign-in is still not tested against a live Samba or Windows domain controller.
- New texts are translated into Russian; other languages show English until translated.

## [0.3.0-pre-alpha.3] - 2026-11-24

People, comments and history: Kerno now knows who edits, lets you discuss a block or a phrase, and keeps a signed,
restorable record of every change.

### Added
- **Profiles and sign-in** (Settings ▸ Accounts & Domain, and the status line at the bottom of the sidebar):
  - Local profile: name, nickname, emoji avatar and an optional PIN. Each profile gets an **Ed25519** key pair; the private
    key is protected by Windows DPAPI and signs your edits.
  - **Samba AD / Windows Active Directory:** detects whether the PC is domain-joined; one click signs in as the current
    Windows domain user (name, `DOMAIN\user`, UPN, SID and security groups from the Windows token and the directory); on a
    machine outside the domain you can type `user@domain.local` or `DOMAIN\user` and a password, checked by the domain
    (Kerberos with NTLM fallback) and never stored.
  - Switch or delete profiles; the sidebar always shows "Local profile: …" or "Domain user DOMAIN\user".
- **Comments:** on a whole block or on a selected phrase (block menu ▸ *Comment on block / Comment on selection*). A soft
  yellow marker shows commented text, a badge on the block opens a pop-over with the threads; a side panel lists every thread
  of the page. Nested replies, edit and delete your own comments, emoji reactions, Open / Resolved status with a
  *Show resolved* filter. Every comment records its author (name, local id or SID, `DOMAIN\user`) and exact time. The
  commented fragment follows the text while you edit it, and is flagged when its words are deleted.
- **Version history** (clock button in the page header): a feed of every change to the page's blocks, properties and
  subpages, filtered by author and date; a colored diff (removed red and struck through, added green and underlined) with who
  and when; a signature check for each entry. *Restore this block to this version* and *Restore the whole page to this
  point* (both undoable with Ctrl+Z; the page is snapshotted first). Continuous typing by one author is one entry; a new
  block, a new author or a pause starts a new one.
- 89 new tests: Ed25519 (RFC 8032 vectors, tampering), account-name and SID parsing, identity service and PIN, comment
  anchoring through edits and undo, replies and permissions, revision grouping, signatures, block and page restore, text
  diff, the view models and two UI flows.

### Changed
- The vault schema is now version 2 (new tables for comments and the revision log). Older Kerno versions refuse to open
  a vault saved by this one.
- The Accounts page is no longer a "stored only" placeholder; its old display-name / email / domain fields are replaced
  by profiles.

### Known limitations
- Access rights do not exist yet, so the log has no permission changes to record; database *views* and templates are not
  logged either (properties, values, page and block edits are).
- Signatures prove that an entry was not altered after it was written and who signed it, on this PC. They are not yet
  exchanged or checked against other people's keys (no LAN collaboration yet).
- Comments are stored in the vault but not synced; they are not part of Undo. The marker is shown on text blocks only
  (blocks commented as a whole show the badge).
- Domain sign-in was tested against fakes and the parsing code, not against a real Samba or Windows domain controller.
- New interface texts are translated into Russian; the other eleven languages show the English text for now.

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
