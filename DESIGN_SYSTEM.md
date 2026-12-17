# Skalda — Design System (`DESIGN_SYSTEM.md`)

> **Mandatory Rule:** Every UI component, dialog, flyout, settings section, overlay, or visual indicator in `Skalda.UI.WinUI` MUST conform to this document. Before creating or modifying any UI element, verify every layout, color, surface, interaction, performance, and localization invariant below.

---

## 1. Grid, Shell Geometry & Spacing

### 1.1. Single Source of Truth (`ShellOuterGap`)
- **Outer & Inter-Zone Gap:** `CoverGeometry.ShellOuterGap = 8` DIP (`Themes/SkaldaSpacing.xaml` → `SkaldaShellOuterGap`).
  - Bottom, right, and left margins of `ContentSheet` equal `ShellOuterGap` (`8 DIP`).
  - Top and bottom insets of `LeftActivityRail` and top inset of `TitleRightPlate` equal `ShellOuterGap` (`8 DIP`).
  - Total top bar height: `CoverGeometry.TitleBarHeight = ShellOuterGap + TitleBarPlateHeight + ShellOuterGap = 60 DIP` (`TitleBarPlateHeight = 44 DIP`).
  - Permanent left activity rail width: `CoverGeometry.ActivityRailWidth = 48 DIP` (`1 DIP` tonal rim + `5 DIP` inner padding = `6 DIP` per side around `36×36 DIP` slots); collapsed left column width: `CoverGeometry.CollapsedRailWidth = ShellOuterGap + ActivityRailWidth = 56 DIP`, paired with the `8 DIP` splitter (`ContentSheet` starts at `64 DIP` when collapsed).
- **Modular Inner Rhythm:** `4 / 8 / 12 DIP` spacing across sidebar items, header controls, cards, dialogs, and Settings panels.

### 1.2. Two-Column Left Zone (`LeftActivityRail` + `WorkspaceTreePane`), Toolbars & Action Bars
- **Permanent `LeftActivityRail` (`48 DIP`):** Single vertical tonal capsule anchored at the far left of the window (`X = 8..56 DIP`, `CornerRadius = 10 DIP`, `1 DIP` tonal rim). Holds all 7 utility actions in two groups—**Top:** `SidebarToggleButton`, `SidebarSearchButton` (`Ctrl+P`), `RailP2PButton` (with live green dot when a P2P host/session is active), `TemplatesButton` (`Ctrl+Shift+N`); **Bottom:** `TrashButton`, `SettingsButton` (`Ctrl+,`), `ProfileButton` (avatar). When `WorkspaceTreePane` collapses or expands, `LeftActivityRail` and all 7 buttons remain completely stationary (`ΔX = 0, ΔY = 0`).
- **100%-Height `WorkspaceTreePane`:** Sits right of `LeftActivityRail` inside `SidebarRoot` (`Layer 1 / ShellLayer`, `ZIndex = 10`, strictly beneath `Layer 2 / OverlayHost` `ZIndex = 100`) and dedicates 100% of window height to Favorites, the Workspace tree, and Shared over network (`RemoteSectionsPanel`), with zero top or bottom utility plates.
- **Shell Icon Slots (`36×36 DIP`):** Window caption buttons (`WindowMinimizeButton`, `WindowMaximizeButton`, `WindowCloseButton`), `Undo` / `Redo`, all 7 `LeftActivityRail` buttons, and right-aligned page actions use `Toolbar.Kind="Shell"` (`ShellGrid.DefaultSlot = 36`, `ShellGrid.ColumnSpacing = 4`).
- **Standard Toolbar Controls (`32 DIP`):** Inline/popover/editor buttons use `32 DIP` height (`Toolbar.Kind="Subtle|Accent|Field"`, `Toolbar.Height = 32`). No clickable control may be smaller than `32×32 DIP` (enforced by `UiHygieneTests`).
- **Unified Corner Radius (`ShellCornerRadius`):** `CoverGeometry.ShellCornerRadius = 10` DIP (`SkaldaSpacing.xaml` → `ShellCornerRadius`, `ShellTopCornerRadius = 10,10,0,0`) and concentric inner corner radius `ShellInnerCornerRadius = 6` DIP across `LeftActivityRail`, `TitleRightPlate`, `PageActionsPlate`, `SettingsCard`, tab spines, and `ContentSheet`.
- **Vertical Page Actions (`PageActionsPlate`):** `Width = 44 DIP`, aligned horizontally beneath `WindowMaximizeButton` (`□`, `ShellGrid.MaximizeCenterFromTrailing`) inside `PageView`'s `Scroller` (`SheetHost`), hidden at rest and revealed on live pointer hover via `Motion.HoverReveal`.

### 1.3. Tabs, Shared X-Container & 2-Tier Floating Index Card Stack
- **Shared Right-Column X-Container (`WorkArea`):** `PageTabs` and `PageHost` / `ContentSheet` / `CoverArea` MUST live inside the single shared right-column container `WorkArea` (`X = 0` relative to `WorkArea`, separated from `WorkspaceTreePane` or `LeftActivityRail` by `ShellOuterGap = 8 DIP`), with WinUI's internal leading template spacers structurally zeroed out—never via negative `_tabList.Margin` or negative `TabContainer.Margin.Left` on the first tab (`|TabLeftPixelX - SheetLeftPixelX| == 0 px`). `TabViewItem` sets `UseSystemFocusVisuals="False"` so focus frames never shift the left spine seam.
- **Tab Sizing & Scrolling:** `MinWidth = 68 DIP`, `MaxWidth = 210 DIP` (`MainWindow.TabScroll.cs`); built-in scroll arrows and permanent scrollbars stay hidden in favor of wheel scrolling and `Ctrl+PageUp` / `Ctrl+PageDown`; tab `×` close button reveals smoothly on hover (`Motion.HoverReveal`, always visible on active tab).
- **2-Tier Floating Card Stack & Non-White Cover Corner Backing:**
  - **Tier 1 (Workspace Above Shell):** A 2-layer Composition `DropShadow` (wide ambient layer `Blur = 34, OffsetY = 4` + focused downward key layer `Blur = 26, OffsetY = 10`, strictly pure black `#000000` with `#FF000000` casters inset by `4.0–5.0 DIP > 2.93 DIP` corner chord so no sharp corner or whitish Mica halo ever leaks past the `10 DIP` arcs) is hosted in `ShellLayer`'s `ShadowReceiver` behind `WorkArea` (clipped left at `CollapsedRailWidth = 56 DIP`), allowing the left elevation shadow to fade smoothly across the `8 DIP` `ShellOuterGap` corridor without sharp `X = 0` cutoff and without smudging `LeftActivityRail`.
  - **Tier 2 (Active Card Above Inactive Spines):** Active tab spine + `PageHost` (`ContentSheet`) form a monolithic front layer visually elevated above background inactive tab spines via directional contact occlusion (`InactiveTabOcclusionLayer` clipped strictly inside inactive `TabSpine` + seamless `CompositionLinearGradientBrush` continuation onto inactive `+16 DIP` `TabTailHost` tails).
  - **4-Corner `10 DIP` Clipping & Zero Corner Fringes:** `PageHost`, `PageRoot`, `PageBody`, `CoverArea`, `PageBodySurfaceBacking`, `SheetSurface`, and `PaperClipHost` enforce uniform `10 DIP` Composition `RectangleClip` / `CornerRadius` across all four corners (with top-left square only when Tab 0 is active). Whenever `SelectedTab.HasCover == true`, `CoverTopCornerBacking` (`Height = 296 DIP`, never full-height `PageHost.Background`) uses opaque `PageView.ComputeCoverBackingColor` matching the cover's top edge tone while `PageBodySurfaceBacking` starts at `Y = 264 DIP`, guaranteeing `0` protruding triangles on bottom corners and `0` white anti-aliasing fringe pixels along the `10 DIP` top-left rounded arc.

---

## 2. Colors, Themes & Adaptive Contrast (`AdaptiveContrastEngine`)

### 2.1. Zero Hardcoded Ink & Icon Colors
- **Prohibited:** Hardcoding `#000000`, `#FFFFFF`, or static `Foreground` colors on text, icons, or borders.
- **Single `ResolvedTheme` Source of Truth (`SystemThemeService`, `ThemeResolver`):** Resolve all theme brushes via `SystemThemeService.ResolveIsDark(themePref)` (`UISettings.GetColorValue(UIColorType.Background)` + live `ColorValuesChanged`), `ThemeDictionaries`, and `ThemeResolver` — never leave root or collapsed overlay subtrees in ambiguous `ElementTheme.Default`, never freeze a theme brush with `StaticResource` in local dictionaries, and never read `Application.Current.Resources` directly when `RootGrid.RequestedTheme` differs from OS theme.

### 2.2. WCAG 2.1 AA & OKLCH Adaptation
- **Contrast Floors (`Core/Theming/Wcag.cs`, `AdaptiveContrastEngine.cs`):**
  - Body, title, badge, and label text: **`>= 4.5:1`** (`AdaptiveContrastEngine.TextRatio`).
  - Icons, borders, scrollbars, and UI graphics: **`>= 3.0:1`** (`AdaptiveContrastEngine.UiRatio`).
- **Hue-Preserving OKLCH Adaptation:** Any user-chosen, peer-assigned, or accent color (including Presence badges, block highlights, rich text colors, and database chips) MUST pass through `AdaptiveContrastEngine.AdaptAccentForContrast` and `AdaptiveContrastEngine.SelectBestInk` without mutating stored database values or hardcoding preset IDs.
- **Live Theme & Palette Sync:** Light ↔ Dark theme switches and Zen/custom palette changes must propagate immediately across all windows, `SettingsView`, `ContentDialog`s, and `Flyout`s (`ThemeResolver`, `MainWindow.Appearance.cs`, `SettingsView.xaml.cs`).

---

## 3. Surfaces, Borders & Transparency

- **Readable Tonal OKLCH Shell Plates & `1 DIP` Rim (`AdaptiveContrastEngine.ComputeTonalShellPlate`, `ComputeTonalPlateBorder`):** Chrome capsules (`LeftActivityRail`, `TitleRightPlate`, `PageActionsPlate`) use hue-preserving OKLCH tonal fills (~82% translucent `-0.09 L` in Light, ~78% translucent `+0.10 L` in Dark, or 100% opaque when `DisableTransparency` is enabled) paired with a `1 DIP` tonal border (`alpha ~ 0.106–0.12`, `BackgroundSizing="InnerBorderEdge"`) so every button capsule separates clearly from the backdrop without muddy neutral gray or specular glare.
- **Borderless Floating Sheet:** `ContentSheet`, `SheetSurface`, `CoverArea`, `PageHost`, and `TabContentPresenter` keep `BorderThickness="0"` and `BorderBrush="Transparent"` (elevation comes strictly from the 2-tier Composition shadow/occlusion system). Never mix XAML `UIElement.Clip` and Composition `visual.Clip` on the same element (`PaperLayer`).
- **Micro-Grain Texture (`PaperTexture`, `PaperLayer`, `Grain`):** **Off by default (`false` / `0.0`)** for clean profiles. When manually enabled in Settings, renders a seamless high-frequency `1×1 px` monochrome high-pass micro-grain capped strictly at **`1.5–3%`** visual opacity (`0.022` Light / `0.018` Dark on pages, `<= 0.03` on Zen backdrop), with zero low-frequency pulp blotches and zero tile seams.
- **Windows 11 `SettingsCard` Standard (`Views/SettingsCard.cs`, `SettingsView.xaml`):** Every preference in the 6 functional Settings sections (`General & Language`, `Appearance & Themes`, `Accounts & Domain`, `Storage & Backups`, `LAN Collaboration`, `About & Licenses`) is laid out as a horizontal `SettingsCard` (`16×16` outline `PathIcon` + title + description on the left; control right-aligned and vertically centered; optional full-width `BottomContent`). Stub/unimplemented Settings categories are strictly forbidden, and `FirewallStatusCard` must always display actual OS firewall status and a working action button.
- **Window Materials:** Support Mica/Acrylic (`Zen` gradients via `GradientEngine`) and solid fallback when `DisableTransparency` is enabled.
- **Vector Chrome Icons:** Strictly `16×16` outline `PathIcon` assets with `1.5 px` stroke generated by `tools/make-icons.py` → `Helpers/IconData.g.cs` (attached via `h:Icons.Name`). Never use raster bitmaps for chrome icons.

---

## 4. Interaction, Hover, Popups & Scrolling

- **Zero-Timer Cursor-Bounds Hover:** All hover-revealed UI (`+` and `⋮⋮` block gutter handles, `PageActionsPlate`, card hover states, right-edge scrollbar trigger) MUST react strictly to live cursor coordinates and continuous hit-test bounds. **`DispatcherTimer`, `DispatcherQueueTimer`, and `Task.Delay` are strictly prohibited for hover show/hide** (the sole permitted timer is gentle fade-out of `OverlayScrollBar` after wheel scrolling stops when pointer is outside the edge zone).
- **Guaranteed Light-Dismiss:** Every menu, picker, and popup (`PickerPopup`, `Flyout`, custom overlays) must dismiss cleanly on outside click (`IsLightDismissEnabled="True"` + root/non-client pointer fallback where needed) and on `Esc`.
- **Overlay Scrollbar (`Helpers/OverlayScrollBar.cs`):** Zero layout footprint (`0 DIP`), pill thumb `4 → 6–7 DIP`, `Opacity = 0` at rest, contrast-adaptive thumb via `AdaptiveContrastEngine.ComputeScrollbarThumb`.
- **`SkaldaMotion` Unified GPU Animation Standard (`Core/Theming/MotionTokens.cs`, `Helpers/Motion.cs`, `AnimationConfigService.cs`):** Route all transitions and hover reveals through `AnimationConfigService` and `MotionTokens` within the unified `140–220 ms` window (`Decelerate = cubic-bezier(0.16, 1.0, 0.3, 1.0)`, `170 ms` enter / `120 ms` exit for overlays & flyouts, `200 ms` `WorkspaceTreePane` collapse/expand, `150 ms` self-healing `Motion.TreeRowReveal` on newly expanded `TreeViewItem` containers — `AddDeleteThemeTransition` on virtualized `TreeViewList` is prohibited so containers never strand at `Opacity = 0` — `160 ms` `Motion.HoverReveal` on cover actions, block `+`/`⋮⋮` gutters, and tab `×` close buttons, and `165 ms` `Motion.ContentSwitch` for tab switches & new blocks). Respects `UISettings.AnimationsEnabled` (`0×` = instant). Prewarm heavy overlays (`Motion.Prewarm`). Interactive moves affecting hit-testing must use XAML transforms (`Motion.SpringFrom` / `Grow` / `ShrinkOut`), never composition-only `Translation` when shifted at rest.
- **Inline Validation:** Forms and dialogs (e.g., PIN entry, direct `IP:Port` connect, share settings) must display clear inline validation errors directly in the form—never fail silently.

---

## 5. Performance, Architecture & Localization

- **Strict Layering:** `Skalda.UI.WinUI → Skalda.ViewModels → Skalda.Core` (enforced by `ArchitectureTests`). No WinUI/Windows references in `Core` or `ViewModels`.
- **UI Thread Discipline:** Zero `LayoutUpdated` storms, zero synchronous network/disk I/O on the UI thread (`ConfigureAwait(false)` in background services, batched UI dispatch).
- **LRU `PageView` Pool Compatibility:** `MainWindow.PageHost.cs` caches up to 12 `PageView` instances via `Visibility` / `IsHitTestVisible`. Any new page-level feature (e.g., CRDT live updates, Presence overlays, chunk progress) must attach/detach cleanly when `Tab` changes or is evicted, without leaking event handlers or resetting local caret/selection.
- **12-Language Localization:** 100% of user-visible strings must live in `src/Skalda.Core/Localization/Strings/<tag>.json` across all **12 supported languages** (`en-US`, `ru-RU`, `ar-SA`, `de-DE`, `es-ES`, `fr-FR`, `it-IT`, `ja-JP`, `ko-KR`, `pt-BR`, `tr-TR`, `zh-CN`) via `h:Loc.*` (XAML) and `L.T` / `L.Plural` (C#), enforced by `DictionaryTests`, `LocalizationCoverageTests`, and `LocalizationCompletenessTests`.
- **Brand & Privacy Neutrality:** Zero mentions of third-party brands, specific AI model/provider names, real corporate domains, or local machine paths in UI, code, or documentation.
