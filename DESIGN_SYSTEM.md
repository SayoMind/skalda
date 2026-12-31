# Skalda — Design System (`DESIGN_SYSTEM.md`)

> [Дизайн-код Windows и проверка экранов](docs/design/windows-ui.md)
>
> **Design Direction:** **Concept A — Warm Tactile Paper & Index Stack («Тактильная картотека»)**
> **Machine-Readable Contract (Windows + Android):** [`docs/design/design-tokens.json`](docs/design/design-tokens.json)
> **Mandatory Rule:** Every UI component, dialog, flyout, settings section, overlay, or visual indicator in `Skalda.UI.WinUI` MUST conform to this document and `docs/design/design-tokens.json`.

---

## 1. Grid, Shell Geometry, Concentric Radii & Spacing

### 1.1. Single Source of Truth (`ShellOuterGap` & Concentric Radii)
- **Outer & Inter-Zone Gap:** `CoverGeometry.ShellOuterGap = 8` DIP (`Themes/SkaldaSpacing.xaml` → `SkaldaShellOuterGap`).
  - Bottom, right, and left margins of `ContentSheet` equal `ShellOuterGap` (`8 DIP`).
  - Top and bottom insets of `LeftActivityRail` and top inset of `TitleRightPlate` equal `ShellOuterGap` (`8 DIP`).
  - Total top bar height: `CoverGeometry.TitleBarHeight = ShellOuterGap + TitleBarPlateHeight + ShellOuterGap = 60 DIP` (`TitleBarPlateHeight = 44 DIP`).
  - Permanent left activity rail width: `CoverGeometry.ActivityRailWidth = 48 DIP` (`1 DIP` tonal rim + `5 DIP` inner padding = `6 DIP` per side around `36×36 DIP` slots); collapsed left column width: `CoverGeometry.CollapsedRailWidth = ShellOuterGap + ActivityRailWidth = 56 DIP`, paired with the `8 DIP` splitter (`ContentSheet` starts at `64 DIP` when collapsed).
- **Mandatory Concentric Radius Law (`R_inner = max(4, R_outer - padding)`):**
  - Computed via `CoverGeometry.ConcentricInnerRadius(outerRadius, padding)`.
  - Outer shell containers (`LeftActivityRail`, `TitleRightPlate`, `PageActionsPlate`, `RemotePageBanner`, `SettingsCard`, `PickerBorder` slash menu, tab spines, `ContentSheet`) use `CoverGeometry.ShellCornerRadius = 10` DIP (`ShellTopCornerRadius = 10,10,0,0`).
  - Nested buttons, hover/active pills, `TabCloseButton`, `BreadcrumbLink`, `RemoteAccessBadge`, slash-menu rows, and sidebar list/tree rows inside `4 DIP` inset containers use strictly concentric `CoverGeometry.ShellInnerCornerRadius = 6` DIP (`10 - 4 = 6`). Code blocks use `8 DIP` outer / `6 DIP` inner toolbar controls; database Select chips use `6 DIP`. Sharp rectangular highlights inside rounded capsules are strictly prohibited.
- **Modular Inner Rhythm:** `4 / 8 / 12 DIP` spacing across sidebar items, header controls, cards, dialogs, and Settings panels.

### 1.2. Two-Column Left Zone (`LeftActivityRail` + `WorkspaceTreePane`), Toolbars & Action Bars
- **LeftActivityRail (48 DIP)** Keep navigation, search, templates and trash together at the top. Separate network, settings and profile by one divider. The group stays fixed when the tree collapses. Compact pages fill the remaining height. Search and trash are dismissible left panels. Reserve menus for short command lists and dialogs for focused workflows.
- **100%-Height `WorkspaceTreePane`:** Sits right of `LeftActivityRail` inside `SidebarRoot` (`Layer 1 / ShellLayer`, `ZIndex = 10`, strictly beneath `Layer 2 / OverlayHost` `ZIndex = 100`) and dedicates 100% of window height to Favorites, the Workspace tree, and Shared over network (`RemoteSectionsPanel`), with one 44 DIP workspace header and no footer plate.
- **Shell Icon Slots (`36×36 DIP`):** Window caption buttons, `Undo` / `Redo`, all 7 `LeftActivityRail` buttons, and right-aligned page actions use `Toolbar.Kind="Shell"` (`ShellGrid.DefaultSlot = 36`, `ShellGrid.ColumnSpacing = 4`, `CornerRadius = 6`).
- **Standard Toolbar Controls (`32 DIP`):** Inline/popover/editor buttons use `32 DIP` height (`Toolbar.Kind="Subtle|Accent|Field"`, `Toolbar.Height = 32`, `CornerRadius = 6`). No clickable control may be smaller than `32×32 DIP` (`UiHygieneTests`).
- **Horizontal Page Actions (`PageActionsPlate`):** Strictly horizontal capsule (`Height = 44 DIP`, 5 × `36×36 DIP` slots + `4 DIP` spacing, never stacking vertically) anchored in the top-right corner of the cover / `PageTopBar` (`12 DIP` trailing inset), visible at the top of the page and revealed on hover or keyboard focus after scrolling with guaranteed WCAG AA `>= 4.5:1` icon contrast.
- **Collapsed Emoji Page Rail (`CollapsedPagesRail`):** When `WorkspaceTreePane` collapses (`140–155 ms` pure GPU Composition), the lower zone of `LeftActivityRail` smoothly reveals a scrollable vertical strip of `36×34 DIP` concentric `6 DIP` page tiles (root pages + active descendant, emoji or vector `page`/`table` fallback, active tactile backing + `3 px` left accent bar, instant `ToolTip`, and `+` new-page button).
- **Active Tab Concave Fillets (`ActiveTabFilletsHost`):** Vector `9 DIP` concave base scoops seamlessly fuse the active tab spine into `ContentSheet` / `CoverArea` (flush left `ΔX = 0 px` + right scoop on `Tab 0`; both scoops on `Tab 1+`), painted strictly to match active sheet or cover pixels with zero 1 px seams across 100/125/150% DPI.

### 1.3. Strict Index Card Stack Invariants (`WorkArea`, `PageTabs`, `ContentSheet`)
1. **Flush `Tab 0` Corner (`ΔX = 0.0 DIP`):**
   - `PageTabs`, `PageTopBar` and `CoverArea` align 10 DIP inside each edge of `ContentSheet`, with WinUI's internal leading template spacers structurally zeroed out—never via negative margins (`|TabLeftPixelX - CoverLeftPixelX| == 0 px`). `TabViewItem` sets `UseSystemFocusVisuals="False"`.
   - When `Tab 0` is active (at scroll start), `ContentSheet` sets `CornerRadius = (0, 10, 10, 10)` so the left edge of `Tab 0` and `ContentSheet` form one razor-straight vertical wall with zero notches, triangles, or step gaps.
   - When `Tab 0` is inactive, `ContentSheet` uses `(10, 10, 10, 10)` and `Tab 0`'s `+16 DIP` GPU `SpriteVisual` tail extends strictly behind `PageHost`, filling the top-left corner pocket with zero backdrop bleed or AA fringe.
2. **Monolithic Active Spine Without Cover:**
   - An active coverless tab spine and `ContentSheet` share the exact same live brush (`PageSurface.Active`) — byte-identical fill across default warm paper (`#FAF7F1` Light / `#25201C` Dark) and all 11 colored papers.
   - **Zero** horizontal borders, hairlines, drop shadows, or occlusion gradients may cross the seam between the active tab spine and `ContentSheet`. `InactiveTabOcclusionLayer` is `Collapsed` on the selected tab, and `TabTailHost` paints a solid continuation behind the `Y = 60` junction.
3. **Strictly Isolated Single-Tab Hover & Close Button Rule:**
   - Hovering an inactive tab softly lifts **only that single tab under the pointer** (`InactiveSpine → InactiveSpineHover`). Group-hovering or shifting brightness/opacity of sibling inactive tabs is strictly prohibited.
   - The `×` close button (`SkaldaTabCloseButtonStyle`) reveals gently on tab hover (`Motion.HoverReveal`), while its rounded `6 DIP` hover pill highlight triggers **strictly when the pointer enters `CloseButton` itself**—never when hovering the rest of the tab spine.
4. **Four layers on Windows** — window backdrop, tools and inactive tabs, active workspace, paper content. See [the Windows guide](docs/design/windows-ui.md) for action grouping and geometry.
   - **Header and active spine** share one quarter-scale silhouette. Animate label and content only. Reuse rear shadows by visible slot. At overflow use whole equal-width slots and step one slot per button press. Keep the header square at the leading edge and the paper rounded throughout scrolling. Use one dark tint across the picture, selected tab and both fillets. Keep history and comments above the page with stable editor bounds. See [Windows motion and resolution](docs/design/windows-ui.md).
   - **Workspace above shell** 2-layer Composition `DropShadow` (`Blur = 26, OffsetY = 3 light / -10 dark` + `Blur = 14, OffsetY = 5 light / 8 dark`, transparent paper casters inset 4 DIP horizontally) hosted in `ShadowReceiver` behind `WorkArea`.
   - **Active card above inactive spines** Adjacent inactive colorless spines separate via subtle left overlap shadow (`InactiveLeftEdgeShadow`) + directional bottom contact occlusion (`InactiveBottomContactShadow`) rather than flat `1 px` dividers.
   - **Covers & Missing-Asset Fallback:** Active covered tabs seamlessly continue the cover's top edge tone with `0` white AA fringe pixels (`CoverTopCornerBacking` `Height = 296 DIP`, `PageBodySurfaceBacking` starting at `Y = 264 DIP`). Unsynced/missing `asset:<sha256>` covers collapse cleanly to sheet color (zero black hole).

---

## 2. Concept A Color System, OKLCH & `AdaptiveContrastEngine`

### 2.1. Surface colors within the four layers
For Windows settings, cards and panel elevation use the windowsLayers section of the token file. Shared theme defaults live in `ConceptATokens.cs` (mirroring `docs/design/design-tokens.json`):

| Level | Surface | Light (`Mica/Glass` / `Matte`) | Dark (`Mica/Glass` / `Matte`) |
|---|---|---|---|
| **L0** | `WindowBackdrop` | `#E9E2D7` | `#14110F` |
| **L1** | `ActivityRail / FloatingPlate` | `#F1EBE1` `84%` / `#F1EBE1` `100%` | `#2F2924` `84%` / `#2F2924` `100%` |
| **L2** | `InactiveTabSpine` (`Hover`) | `#F1EBE1` (`#F6F1E9`) | `#1D1815` (`#241E1A`) |
| **L3** | `ActiveContentSheet` | `#FAF7F1` | `#25201C` |
| **L4** | `ElevatedCard / Banner` | `#F3EDE3` | `#2F2924` |
| **L5** | `RecessedWell (Code / Input)` | `#EFE8DC` | `#1B1714` |
| — | `InkPrimary` / `InkSecondary` | `#241E1A` (`15.4:1`) / `#635A52` (`6.3:1`) | `#EDE6DC` (`13.0:1`) / `#B2A89C` (`6.9:1`) |

### 2.2. Curated Accents, Tinted Papers & Dynamic Harmony
- **8 Curated Autumn/Forest Accents (OKLCH, `>= 5.1:1`):** Cranberry (default: `#B3434E` Light / `#DB7177` Dark), Rowan, Ochre, Pine Moss, Fjord Teal, Storm Slate, Damson Plum, and monochrome Espresso — plus any custom hex seed adapted via `ConceptATokens.AdaptCustomAccent` / `AdaptiveContrastEngine.AdaptAccentForContrast`.
- **12 Paper Tones (`default` + 11 `PageColors.Presets`):** `PageColors.Adapt()` computes a complete hue-harmonized `PagePalette` (`Background`, `Text`, `SecondaryText`, `InactiveTab`, `InactiveTabHover`, `ElevatedCard`, `CodeWell`, `BorderTint`, `Strip`) so P2P banners, code blocks, cards, and borders on tinted pages inherit the paper's OKLCH hue with zero muddy neutral gray boxes.
- **Dynamic Harmony (`AdaptiveContrastEngine.HarmonizePageAccent`):** When a colored page clashes complementarily (`135° <= ΔH <= 225°`) with the user accent, page-local decorative accents dampen chroma by `22%` (`C × 0.78`) and re-verify WCAG `>= 4.8:1` against the tinted sheet while keeping full accent saturation in shell chrome.
- **WCAG 2.1 AA Floors (`Wcag.cs`, `AdaptiveContrastEngine.cs`):**
  - Zero hardcoded `#000000` / `#FFFFFF` ink colors.
  - Body, title, badge, and label text: **`>= 4.5:1`** (`TextRatio`).
  - Icons, borders, scrollbars, and UI graphics: **`>= 3.0:1`** (`UiRatio`).
  - 6-color warm OKLCH Presence palette (`Ochre`, `Cranberry`, `Moss`, `Slate`, `Plum`, `Terracotta`) and semantic P2P statuses (`Live`, `Reconnecting`, `Offline`, `Error`, `Synced`) all enforce `>= 4.5:1`.

---

## 3. Surfaces, Transparency & Micro-Grain

- **Readable Tonal OKLCH Shell Plates & `1 DIP` Rim (`ComputeTonalShellPlate`, `ComputeTonalPlateBorder`):** Chrome capsules (`LeftActivityRail`, `TitleRightPlate`, `PageActionsPlate`) use hue-preserving warm OKLCH tonal fills (~82–84% translucent in Glass/Mica mode, 100% crisp opaque when `DisableTransparency` is enabled) paired with a `1 DIP` tonal rim (`BackgroundSizing="InnerBorderEdge"`).
- **Borderless Floating Sheet:** `ContentSheet`, `SheetSurface`, `CoverArea`, `PageHost`, and `TabContentPresenter` keep `BorderThickness="0"` and `BorderBrush="Transparent"`. Never mix XAML `UIElement.Clip` and Composition `visual.Clip` on the same element (`PaperLayer`).
- **Micro-Grain Texture (`PaperTexture`, `PaperLayer`):** **Off by default (`false` / `0.0`)**. When enabled, renders a seamless `1×1 px` monochrome high-pass micro-grain capped at `2.2%` Light / `1.8%` Dark exclusively on paper sheets (never over covers).
- **Windows 11 `SettingsCard` Standard (`Views/SettingsCard.cs`, `SettingsView.xaml`):** All 6 functional Settings sections use horizontal `SettingsCard`s (`16×16` outline `PathIcon` + title + description + right-aligned control).
- **Vector Chrome Icons:** Strictly `16×16` outline `PathIcon` assets (`1.5 px` stroke) generated by `tools/make-icons.py` → `Helpers/IconData.g.cs`.

---

## 4. Interaction, Hover, Popups & Scrolling

- **Zero-Timer Cursor-Bounds Hover:** All hover-revealed UI (`+` and `⋮⋮` block gutter handles, `PageActionsPlate`, card hover states, right-edge scrollbar trigger) reacts strictly to live cursor coordinates with zero `DispatcherTimer` / `DispatcherQueueTimer` / `Task.Delay` show/hide delays.
- **Guaranteed Light-Dismiss:** Every menu, picker, and popup dismisses cleanly on outside click and `Esc`.
- **Overlay Scrollbar (`Helpers/OverlayScrollBar.cs`):** `0 DIP` layout footprint, pill thumb `4 → 6–7 DIP`, `Opacity = 0` at rest, contrast-adaptive thumb.
- **`SkaldaMotion` Unified GPU Animation Standard (`MotionTokens.cs`, `Motion.cs`, `AnimationConfigService.cs`):** `Decelerate = cubic-bezier(0.16, 1.0, 0.3, 1.0)`, `130 ms` hover fills, `160 ms` `HoverReveal`, `170 ms` enter / `120 ms` exit for overlays & flyouts, `180–200 ms` `WorkspaceTreePane` slide, `150 ms` `TreeRowReveal`, `165 ms` `ContentSwitch`. Respects `UISettings.AnimationsEnabled` (`0×` = instant).

---

## 5. Performance, Architecture & Localization

- **Strict Layering:** `Skalda.UI.WinUI → Skalda.ViewModels → Skalda.Core` (`ArchitectureTests`).
- **LRU `PageView` Pool Compatibility:** `MainWindow.PageHost.cs` caches up to 12 `PageView` instances via `Visibility` / `IsHitTestVisible`.
- **12-Language Localization:** 100% of user-visible strings live in `src/Skalda.Core/Localization/Strings/<tag>.json` across all 12 supported languages (`en-US`, `ru-RU`, `ar-SA`, `de-DE`, `es-ES`, `fr-FR`, `it-IT`, `ja-JP`, `ko-KR`, `pt-BR`, `tr-TR`, `zh-CN`), verified by `DictionaryTests`, `LocalizationCoverageTests`, and `LocalizationCompletenessTests`.
- **Brand & Privacy Neutrality:** Zero mentions of third-party brands, specific AI model/provider names, real corporate domains, or local machine paths in UI, code, or documentation.
