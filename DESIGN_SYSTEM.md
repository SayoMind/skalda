# Skalda — Design System (`DESIGN_SYSTEM.md`)

> **Mandatory Rule:** Every UI component, dialog, flyout, settings section, overlay, or visual indicator in `Skalda.UI.WinUI` MUST conform to this document. Before creating or modifying any UI element, verify every layout, color, surface, interaction, performance, and localization invariant below.

---

## 1. Grid, Shell Geometry & Spacing

### 1.1. Single Source of Truth (`ShellOuterGap`)
- **Outer & Inter-Zone Gap:** `CoverGeometry.ShellOuterGap = 8` DIP (`Helpers/SkaldaSpacing.xaml` → `SkaldaShellOuterGap`).
  - Bottom, right, and left margins of `ContentSheet` equal `ShellOuterGap` (`8 DIP`).
  - Top and bottom insets of the top shell plates (`SidebarTogglePlate`, `TitleRightPlate`) equal `ShellOuterGap` (`8 DIP`).
  - Total top bar height: `CoverGeometry.TitleBarHeight = ShellOuterGap + TitleBarPlateHeight + ShellOuterGap = 60 DIP` (`TitleBarPlateHeight = 44 DIP`).
  - Collapsed sidebar rail width: `CoverGeometry.CollapsedRailWidth = ShellOuterGap + SidebarPlateWidth = 52 DIP` (`SidebarPlateWidth = 44 DIP`), paired with the `8 DIP` splitter.
- **Modular Inner Rhythm:** `4 / 8 / 12 DIP` spacing across sidebar items, header controls, cards, dialogs, and Settings panels.

### 1.2. Shell Buttons, Toolbars & Action Bars
- **Shell Icon Slots (`36×36 DIP`):** Window caption buttons (`WindowMinimizeButton`, `WindowMaximizeButton`, `WindowCloseButton`), `Undo` / `Redo`, `SidebarToggleButton`, `SidebarSearchButton`, and right-aligned page actions use `Toolbar.Kind="Shell"` (`ShellGrid.DefaultSlot = 36`, `ShellGrid.ColumnSpacing = 4`).
- **Standard Toolbar Controls (`32 DIP`):** Inline/popover/editor buttons use `32 DIP` height (`Toolbar.Kind="Subtle|Accent|Field"`, `Toolbar.Height = 32`). No clickable control may be smaller than `32×32 DIP` (enforced by `UiHygieneTests`).
- **Symmetric Top Plates & Unified Corner Radius (`ShellCornerRadius`):** `CoverGeometry.ShellCornerRadius = 10` DIP (`SkaldaSpacing.xaml` → `ShellCornerRadius`, `ShellTopCornerRadius = 10,10,0,0`), `ShellPlatePadding = 4` DIP, and strictly concentric inner corner radius `ShellInnerCornerRadius = 6` DIP across `SidebarTogglePlate`, `SidebarFooterCard`, `TitleRightPlate`, `PageActionsPlate`, tab spines, and `ContentSheet`. All top plates share `44 DIP` height and symmetric `8 DIP` outer clearance.
- **Monolithic 3-Row Sidebar & Strict 3-Layer Z-Order (`MainWindow.xaml`, `MainWindow.Sidebar.cs`):** `SidebarRoot` owns Row 0 (`SidebarTogglePlate`), Row 1 (`SidebarTreeArea`, collapsed to vertical spacer in 52 DIP rail mode), and Row 2 (`SidebarFooterCard`) inside Layer 1 (`ShellLayer`, `ZIndex = 10`), strictly beneath Layer 2 (`OverlayHost` / `SettingsOverlay` / `SearchOverlay` / `TrashOverlay`, `ZIndex = 100`) and above Layer 0 (`ThemeLayer` / `AppTitleBar`, `ZIndex = 0`).
- **Vertical Page Actions (`PageActionsPlate`):** `Width = 44 DIP`, aligned horizontally beneath `WindowMaximizeButton` (`□`, `ShellGrid.MaximizeCenterFromTrailing`) inside `PageView`'s `Scroller` (`SheetHost`), hidden at rest and revealed on live pointer hover.

### 1.3. Tabs, Shared X-Container & Seamless Sheet Seam
- **Shared Right-Column X-Container (`WorkArea`):** `PageTabs` (`TabListView`, `ScrollViewer`, `ScrollContentPresenter`, `TabsItemsPresenter`, `TabViewItem[0]`) and `PageHost` / `ContentSheet` / `CoverArea` MUST live inside the single shared right-column container `WorkArea` (`X = 0` relative to `WorkArea`, separated from sidebar plates by `ShellOuterGap = 8 DIP`), with WinUI's internal leading template spacers structurally zeroed out—never via negative `_tabList.Margin` or negative `TabContainer.Margin.Left` on the first tab (`|TabLeftPixelX - SheetLeftPixelX| <= 1 px`).
- **Tab Sizing:** `MinWidth = 68 DIP`, `MaxWidth = 210 DIP` (`MainWindow.TabScroll.cs`), compact mode triggered only when strip capacity `< 96 DIP` per tab.
- **Tab Strip Scrolling:** Built-in scroll arrows and permanent scrollbars remain hidden; horizontal navigation uses pointer wheel scrolling (`MainWindow.TabScroll.cs`) and `Ctrl+PageUp` / `Ctrl+PageDown`.
- **Zero-Pixel Seam & Index Card Stack («Картотека»):** `WorkArea` uses a strict 4-tier Z-order: `ShadowReceiver` (`ZIndex = 0`) < `PageTabs` (`ZIndex = 1`, clipped horizontally to `[0, WorkArea.ActualWidth]`) < opaque `PageHost` / `EmptyPageSurface` (`ZIndex = 2`, `Alpha = 255` `ActivePageSurfaceBrush`) < `TabPaper` (`ZIndex = 3`). Every `TabViewItem` keeps its `52 DIP` layout/hit-test height (`Y = 8..60`), while its non-hit-testable `TabSpine` (and `SkaldaTabCover`) extends `+16 DIP` downward (`TabTailHeight = 16` > `ShellCornerRadius = 10`, `Y = 60..76`, inside `TabListView`'s `Padding="0,8,0,16"`) directly **behind** `PageHost`. As a result:
  - When Tab 0 is inactive (`EffectiveSheetCorners = 10,10,10,10`), the `10×10 DIP` top-left rounded corner pocket shows strictly Tab 0's spine color with **zero pixels of window backdrop** and **zero tail bleed-through** inside the opaque sheet (`Y = SheetTop + 8 DIP`).
  - When Tab 0 is active (`EffectiveSheetCorners = 0,10,10,10`), or when any tab is active at fractional DPI (100%–200%), the active spine's `+16 DIP` tail behind `PageHost` guarantees a `0 px` seam and `ΔX = 0 px` (`|TabLeftPixelX - SheetLeftPixelX| == 0`).

---

## 2. Colors, Themes & Adaptive Contrast (`AdaptiveContrastEngine`)

### 2.1. Zero Hardcoded Ink & Icon Colors
- **Prohibited:** Hardcoding `#000000`, `#FFFFFF`, or static `Foreground` colors on text, icons, or borders.
- **Dynamic Theme Resolution:** Resolve all theme brushes via `ThemeDictionaries`, `ActualTheme`, and `ThemeResolver` (never freeze a theme brush with `StaticResource` in local dictionaries or read `Application.Current.Resources` directly when `RootGrid.RequestedTheme` differs from OS theme).

### 2.2. WCAG 2.1 AA & OKLCH Adaptation
- **Contrast Floors (`Core/Theming/Wcag.cs`, `AdaptiveContrastEngine.cs`):**
  - Body, title, badge, and label text: **`>= 4.5:1`** (`AdaptiveContrastEngine.TextRatio`).
  - Icons, borders, scrollbars, and UI graphics: **`>= 3.0:1`** (`AdaptiveContrastEngine.UiRatio`).
- **Hue-Preserving OKLCH Adaptation:** Any user-chosen, peer-assigned, or accent color (including Presence badges, block highlights, rich text colors, and database chips) MUST pass through `AdaptiveContrastEngine.AdaptAccentForContrast` and `AdaptiveContrastEngine.SelectBestInk` without mutating stored database values or hardcoding preset IDs.
- **Live Theme & Palette Sync:** Light ↔ Dark theme switches and Zen/custom palette changes must propagate immediately across all windows, `SettingsView`, `ContentDialog`s, and `Flyout`s (`ThemeResolver`, `MainWindow.Appearance.cs`, `SettingsView.xaml.cs`).

---

## 3. Surfaces, Borders & Transparency

- **Tonal OKLCH Shell Plates (`AdaptiveContrastEngine.ComputeTonalShellPlate`):** Chrome plates (`CardGrid`, `Toolbar.Plate`, `SidebarFooterCard`, `SidebarTogglePlate`, `TitleRightPlate`) use hue-preserving OKLCH tonal fills (~68% translucent, or 100% opaque when `DisableTransparency` is enabled) shifted +7% lightness in Dark and -5% in Light, with `ControlElevationBorderBrush` zeroed out—no specular top-edge glare.
- **Borderless Floating Sheet & Composition Levitation Shadow:** `ContentSheet`, `SheetSurface`, `CoverArea`, `PageHost`, and `TabContentPresenter` MUST have `BorderThickness="0"` and `BorderBrush="Transparent"` (zero perimeter stroke, rim, `ControlElevationBorderBrush`, or `CardStrokeColorDefaultBrush` bleed). Elevation comes from a dedicated `Windows.UI.Composition` `DropShadow` layer in `ShadowReceiver` behind `ContentSheet` (`Color = #000000`, `Offset = (0, 7)` strictly downward, `BlurRadius = 28`, `Opacity = 0.36` Dark / `0.18` Light, `ShadowHorizontalInset = 4 DIP` on left/right sides, and `ShadowReceiver.Clip` at `X >= 0, Y >= 60` extending across the bottom/right `ShellOuterGap` so zero dark shadow ever bleeds into the left `ShellOuterGap` or onto sidebar plates). Never mix XAML `UIElement.Clip` and Composition `visual.Clip` on the same element (e.g., `PaperLayer`).
- **Window Materials:** Support Mica/Acrylic (`Zen` gradients via `GradientEngine`) and solid fallback when `DisableTransparency` is enabled.
- **Vector Chrome Icons:** Strictly `16×16` outline `PathIcon` assets with `1.5 px` stroke generated by `tools/make-icons.py` → `Helpers/IconData.g.cs` (attached via `h:Icons.Name`). Never use raster bitmaps for chrome icons.

---

## 4. Interaction, Hover, Popups & Scrolling

- **Zero-Timer Cursor-Bounds Hover:** All hover-revealed UI (`+` and `⋮⋮` block gutter handles, `PageActionsPlate`, card hover states, right-edge scrollbar trigger) MUST react strictly to live cursor coordinates and continuous hit-test bounds. **`DispatcherTimer`, `DispatcherQueueTimer`, and `Task.Delay` are strictly prohibited for hover show/hide** (the sole permitted timer is gentle fade-out of `OverlayScrollBar` after wheel scrolling stops when pointer is outside the edge zone).
- **Guaranteed Light-Dismiss:** Every menu, picker, and popup (`PickerPopup`, `Flyout`, custom overlays) must dismiss cleanly on outside click (`IsLightDismissEnabled="True"` + root/non-client pointer fallback where needed) and on `Esc`.
- **Overlay Scrollbar (`Helpers/OverlayScrollBar.cs`):** Zero layout footprint (`0 DIP`), pill thumb `4 → 6–7 DIP`, `Opacity = 0` at rest, contrast-adaptive thumb via `AdaptiveContrastEngine.ComputeScrollbarThumb`.
- **GPU-First Motion (`Core/Theming/MotionTokens.cs`, `Helpers/Motion.cs`):** Route all transitions through `AnimationConfigService` and `MotionTokens` (`160 ms` decelerate enter, `120 ms` ease-in exit, `0×` = instant). Prewarm heavy overlays (`Motion.Prewarm`). Interactive moves affecting hit-testing must use XAML transforms (`Motion.SpringFrom` / `Grow` / `ShrinkOut`), never composition-only `Translation`.
- **Inline Validation:** Forms and dialogs (e.g., PIN entry, direct `IP:Port` connect, share settings) must display clear inline validation errors directly in the form—never fail silently.

---

## 5. Performance, Architecture & Localization

- **Strict Layering:** `Skalda.UI.WinUI → Skalda.ViewModels → Skalda.Core` (enforced by `ArchitectureTests`). No WinUI/Windows references in `Core` or `ViewModels`.
- **UI Thread Discipline:** Zero `LayoutUpdated` storms, zero synchronous network/disk I/O on the UI thread (`ConfigureAwait(false)` in background services, batched UI dispatch).
- **LRU `PageView` Pool Compatibility:** `MainWindow.PageHost.cs` caches up to 12 `PageView` instances via `Visibility` / `IsHitTestVisible`. Any new page-level feature (e.g., CRDT live updates, Presence overlays, chunk progress) must attach/detach cleanly when `Tab` changes or is evicted, without leaking event handlers or resetting local caret/selection.
- **12-Language Localization:** 100% of user-visible strings must live in `src/Skalda.Core/Localization/Strings/<tag>.json` across all **12 supported languages** (`en-US`, `ru-RU`, `de-DE`, `es-ES`, `fr-FR`, `it-IT`, `ja-JP`, `ko-KR`, `pl-PL`, `pt-BR`, `tr-TR`, `zh-CN`) via `h:Loc.*` (XAML) and `L.T` / `L.Plural` (C#), enforced by `DictionaryTests`, `LocalizationCoverageTests`, and `LocalizationCompletenessTests`.
- **Brand & Privacy Neutrality:** Zero mentions of third-party brands, specific AI model/provider names, real corporate domains, or local machine paths in UI, code, or documentation.
