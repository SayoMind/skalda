# Changelog

All notable changes to Skalda. The format follows [Keep a Changelog](https://keepachangelog.com/);
versions follow [Semantic Versioning](https://semver.org/).

Skalda is developed with AI assistance. It is public beta software: keep regular backups of your notes.

## [Unreleased]

## [0.4.0-beta.14] - 2026-12-31

- Windows displays whole tabs at overflow with one-slot navigation and a continuous cover edge.
- Grouped sidebar tools, reduced tree insets and moved search and trash to left overlays.
- Rounded scrolling paper, deeper layered shadows and warm dark-mode edge lighting.
- Matched dark tints across uploaded artwork, solid covers, presets and active tabs. Smoothed ridge highlights and large page emoji.

## [0.4.0-beta.13] - 2026-12-30

### Интерфейс Windows
- Стабилизированы стык листа с обложкой и скругления вкладок при переполнении полосы.
- Обложка и активный корешок получили общую тень. Тени листа, задних вкладок и панелей отделены друг от друга.
- Комментарии и история открываются поверх документа. Отступ дочерних страниц уменьшен с 16 до 10 DIP.
- Обложки подстраиваются под ширину и масштаб экрана. Увеличены эмодзи и размер ячеек в палитре.

## [0.4.0-beta.12] - 2026-12-30

### Интерфейс Windows
- Исправлена чёрная вспышка под корешком вкладки при создании страницы. Геометрия стыка обновляется перед отрисовкой кадра.
- Лист выступает за края обложки на 10 DIP с каждой стороны. Без обложки над листом остаётся затенённая полоса с командами.
- Команды страницы видны сразу после открытия. Обновлены подложки панелей, оформление меню и полей, значки инструментов баз данных.

## [0.4.0-beta.11] - 2026-12-30

### Интерфейс Windows
- Убраны две соседние стрелки в заголовке пространства. Нажмите на название, чтобы выбрать хранилище, на плюс для новой страницы или на многоточие для шаблонов, баз и импорта.
- Кнопки в верхней части окна выровнены по одной сетке. В дереве страниц больше места для названий. При наведении плюс заменяет значок страницы, сохраняя ширину текста.
- Активная вкладка выступает над соседними. Подложки инструментов, рабочая область и лист под обложкой получили отдельные тени.
- В настройках, базах данных, поиске и корзине усилено разделение поверхностей. В дизайн-код добавлены правила четырёх слоёв и проверки геометрии команд.

## [0.4.0-beta.10] - 2026-12-30

### Интерфейс Windows
- Убраны светлые полосы над окном и на обложке при прокрутке. Смягчены тени листа, выровнены заголовки и текст.
- В боковой панели плюс создаёт страницу, а стрелка справа открывает меню создания и импорта. Сокращены названия новых русскоязычных примеров.
- Встроенные базы получают больше места. В календаре названия задач занимают до двух строк, а список остальных задач дня открывается по нажатию на счётчик.
- В узких карточках настроек элементы управления переходят под описание. Обновлены отступы и навигация с клавиатуры.
- Добавлены дизайн-код Windows и сценарий визуальной проверки разделов.

## [0.4.0-beta.9] - 2026-12-30

### Сохранность данных
- Перед закрытием окна и сменой профиля Skalda сохраняет незавершённые правки. Изменения, полученные из другого окна или от участника совместной работы, больше не затираются устаревшей командой отмены.
- Резервные копии сохраняют историю, комментарии, избранное и рукописные заметки. Очистка вложений учитывает файлы, на которые ссылаются прошлые версии страниц.
- Если повреждены метаданные хранилища, Skalda восстанавливает их отдельно, сохраняя исходную базу данных.

### Надёжность интерфейса
- Исправлено аварийное завершение при закрытии окна во время анимации панели. Поиск корректно обрабатывает смену результатов и повторное открытие после закрытия.
- Поиск и меню профиля получили отдельные кнопки закрытия. Галерею шаблонов и окно «Рядом и сеть» теперь можно закрыть щелчком по затемнённой области над панелью.
- При дублировании страницы учитываются последние правки. Копии блоков получают собственные идентификаторы.

### Совместная работа и установка
- Улучшена синхронизация форматированного текста и существующих баз данных между устройствами. Skalda проверяет источник дерева разделов и отклоняет некорректные данные до записи.
- Режим «Только чтение» распространяется на свойства страниц, комментарии, перенос блоков, ячейки, структуру и представления базы данных.
- Установщик проверяет размер и количество файлов перед распаковкой. Если занятый файл мешает удалению, запись приложения сохраняется для повторной попытки.

### Оформление
- На активной вкладке затемнение края больше не перекрывает крестик. В меню команд и упоминаний помещаются шесть полных строк, а в панели эмодзи — семь рядов.
- В редакторе выровнены отступы между сворачиваемыми блоками, выносками и кодом. В таблицах стали заметнее подписи вычислений, а карточки доски и галереи поддерживают двухстрочные заголовки.
- В меню профиля убрана повторная кнопка создания профиля. Длинные подписи действий переносятся на следующую строку.

## [0.4.0-beta.8] - 2026-12-26

*Public Beta — Developed with AI assistance.*

### Added
- **Свёрнутое дерево страниц в вертикальную эмодзи-ленту (`CollapsedPagesRail`):** при сворачивании сайдбара корневые страницы и активная вложенная страница отображаются прямо в левой панели (`36×34 DIP` с эмодзи или векторными иконками, подсветкой активной страницы, мгновенными подсказками, скроллом, кнопкой `+` и плавным GPU-переходом `140–155 мс`).
- **Вогнутые филлеты корешка активной вкладки:** возвращены векторные `9 DIP` сопряжения основания активной вкладки с листом и обложкой (ровный левый край на `Tab 0`, сопряжения с обеих сторон на `Tab 1+`, точное совпадение цвета при 100/125/150% DPI и адаптивная ширина вкладок до `260 DIP`).

### Changed
- **Единая темизация Концепта A без конфликта градиентов:** удалён устаревший раздел Zen-градиентов (старый флаг `gradient.enabled` безопасно отключается при загрузке `settings.json`); системные ресурсы `AccentButton*`, `ToggleSwitch*`, `CheckBox*`, `Slider*`, `RadioButton*` и диалоги полностью переведены на палитры и 8 акцентов Концепта A с мгновенной перерисовкой поддерева при смене темы/акцента и нейтральной кнопкой «Закрыть» в окне «Рядом / Сеть».
- **Чистое дерево страниц без ложной подсветки папок:** убрана фоновая карточка вокруг раскрытых папок в `PagesTree`, добавлена тихая вертикальная направляющая `1 px` для вложенности, а тактильная подложка и акцентная полоска `3 px` оставлены строго для активной страницы; создание стартовых страниц (`SeedWelcome`) сделано идемпотентным.
- **Плавное переключение видов БД и выпадающие меню вниз:** переключение между Таблицей, Канбаном, Календарём, Галереей и Списком выполняется без пересборки дерева и скачков скролла (`FadeSwitch` `100 мс` и плавный индикатор `SlideFastX` `110 мс`), а меню `+` и выпадающие панели БД всегда открываются вниз, не перекрывая вкладки.
- **Улучшенные обложки и широкоэкранная типографика:** все 30 процедурных обложек Концепта A обновлены до высокого разрешения `2560×440` с деликатным микрозерном и глубиной, галерея выбора расширена до 4 колонок, `PageActionsPlate` закреплена горизонтальной капсулой в верхнем правом углу, блоки Toggle и Callout получили тактильные карточки, ширина чтения откалибрована до `800–820 DIP`, `/`-меню расширено до `340 DIP`, а карточки Галереи шаблонов выровнены без обрезания.
- **Очистка интерфейса Настроек и «Рядом / Сеть»:** убрана дублирующая кнопка шестерёнки рядом с тумблером узла, список языков заменён компактным выпадающим списком, а кнопки действий Хранилища и P2P вынесены в нижнюю полосу карточек без обрезания подписей.

### Fixed
- **Залипание оверлеев Настроек и Поиска:** устранены гонки `CompositionScopedBatch`, добавлены счётчик поколений и страховочный таймер сворачивания, мгновенное восстановление кликабельности `LeftActivityRail` и взаимное исключение оверлеев при многократном открытии и закрытии через `×`, `Esc` и клик по фону.
- **UAC-повышение для правил Брандмауэра Windows и автоскрываемое уведомление:** добавлен headless-режим `--configure-firewall` до инициализации XAML с корректным запуском `runas`, обработкой отмены UAC (`Win32Exception 1223`), повторной проверкой статуса, автоскрытием уведомления через 7 секунд, сохранением `firewallPromptDismissed` и локализацией на всех 12 языках.

## [0.4.0-beta.7] - 2026-12-25

### Added
- 30 новых встроенных обложек в стиле Концепта A (вместо старых стоковых) и флагманская обложка для стартовой страницы.
- 8 рабочих осенне-лесных акцентов Концепта A в Настройках с динамической гармонизацией интерфейса.
- Поддержка рукописных блоков (`BlockType.Ink`) с Android (рендер кэшированного PNG-превью, дублирование и импорт/экспорт).
- Единая панель локальной сети («Рядом / Сеть») и структурированное логирование P2P.

### Fixed
- P2P и CRDT: выровнен TLS SNI (`skalda.p2p.local`), исправлен обрыв сессии после 36 с простоя (прикладной heartbeat), починена многократная синхронизация заголовка, добавлен живой Presence на заголовке (`__title__`) со сбросом при потере фокуса, очистка relayed ghost-аватаров, автоперекачка битых ассетов и валидация входящего JSON.
- Интерфейс и Windows 10: восстановлены клики по всем кнопкам левого меню, переделана анимация сайдбара на GPU без шлейфов и сжатия текста, устранён клиппинг слэш-меню `/`, `IncomingInviteCard`, `RemotePageBanner` и колонки `Done` в Канбане, выровнен контраст на светлых обложках.
- Данные и стабильность: исправлен парсинг чисел `12,5` и процентов в `ru-RU`, перехвачены `RegexMatchTimeoutException` в формулах и необработанные `async void`, добавлена защита старта от битых конфигов и таймаут `LoadDomainInfoAsync`, сохранены обложки `cover:*` при Markdown round-trip.
- Установщик `Skalda.Setup`, утечки таймеров/сокетов и пропуски локализации.

## [0.4.0-beta.6] - 2026-12-25

*Public Beta — Developed with AI assistance.*

### Added
- **New Skalda `K2B` (Two-Tier Deck) App Icon & 6 Selectable Color Skins (`AppIconThemes.cs`, `AppIconService.cs`, `SkaldaAppIconView.cs`, `tools/make-icon.ps1`):**
  - Generated crisp multi-layer Windows 11 shaped-silhouette `.ico` assets (each containing all 9 frames: `16, 20, 24, 32, 40, 48, 64, 128, 256 px` with smooth anti-aliasing and transparent backgrounds) for all 6 Concept A skins (`paper`, `walnut`, `cranberry`, `ochre`, `moss`, `slate`), plus SVG, PNG, and monochrome brand marks.
  - Added the **App icon color** (`app.iconColor`) 3×2 selector card in **Settings → Appearance & Themes** with pure vector `K2B` previews, WCAG AA contrast in Light/Dark/Zen modes, and a calm Windows taskbar pinning hint across all 12 languages.
  - Added instant live icon switching via `AppWindow.SetIcon` (updating the window, taskbar, `Alt+Tab`, and About logo without restarting) alongside best-effort Desktop / Start Menu `.lnk` icon synchronization (`IShellLinkW` + `SHChangeNotify`).
  - Added `AppIconTheme` persistence in `AppearanceSettings` (default `paper`, backward-compatible with older `settings.json` files and safe fallback on unknown values) with unit and UI tests (`AppIconThemesTests`, `ThemingSettingsTests`, `AppearanceFlowTests`).

### Changed
- **Default Application & Installer Icon (`Skalda.UI.WinUI.csproj`, `Skalda.Setup.csproj`, `SettingsView.xaml`):**
  - Replaced the legacy application icon, installer executable/header icon (`skalda-icon-64.png`), and About dialog emblem with the new `K2B` Warm Paper (`paper`) icon and live reactive `SkaldaAppIconView`.

## [0.4.0-beta.5] - 2026-12-25

*Public Beta — Developed with AI assistance.*

### Added
- **Concept A ("Warm Tactile Paper & Index Stack") Design Code (`docs/design/design-tokens.json`, `DESIGN_SYSTEM.md`, `ConceptATokens.cs`):**
  - Added machine-readable `docs/design/design-tokens.json` as the single source of truth for Light/Dark 6-level surface ladders, Matte (`DisableTransparency`) surfaces, 8 calibrated OKLCH autumn/forest accents (Cranberry default) + custom seed adaptation (`>= 4.5:1` WCAG AA), 12-paper color matrix, P2P semantic states, 6-color Presence palette, database tags, concentric corner radii (`R_inner = max(4, R_outer - padding)`), index-card shadows, typography, and motion curves.

### Changed
- **Warm Tactile Light & Dark Themes, Accents & Matte Mode (`App.xaml`, `ThemeResolver.cs`, `ShellGrid.cs`, `Toolbar.cs`, `MainWindow.Appearance.cs`, `ThemeSpec.cs`, `Wcag.cs`, `P2PCoordinator.cs`):**
  - Rolled out warm cotton Light (`#E9E2D7` → `#F1EBE1` → `#FAF7F1`, espresso ink `#241E1A`) and anti-halation Dark (`#14110F` → `#1D1815` → `#25201C`, warm parchment ink `#EDE6DC`) themes, calibrated warm Mica tint and clean Matte (`DisableTransparency`) plates.
  - Overrode the WinUI 3 `SystemAccentColor*` ramp and control brushes so `CheckBox`, `ToggleSwitch`, `Slider`, `ListView` selection pills, quote bars, and primary buttons uniformly use Concept A Cranberry (`#B3434E` Light / `#DB7177` Dark).
- **Index Card Stack, Colored Pages & Concentric Geometry (`MainWindow.Surface.cs`, `MainWindow.xaml`, `PageColors.cs`, `AdaptiveContrastEngine.cs`, `CoverGeometry.cs`, `PageView.xaml.cs`, `BlockView.xaml/.cs`, `PageEditorView.xaml`, `DbUi.cs`, `PageColorPicker.cs`, `SettingsView.xaml`):**
  - Enforced pixel-flush `Tab 0` corner alignment (`ΔX = 0 px`), a monolithic seam-free active coverless tab spine, strictly isolated single-tab hover with soft overlap and bottom contact shadows (`×` close button highlights only over `×`), and concentric `6 DIP` inner corners inside `10 DIP` shell capsules, slash menu, code wells, and settings navigation.
  - Upgraded all 11 colored page palettes so `InactiveTabHover`, `ElevatedCard`, `CodeWell`, `RemotePageBanner`, and `BorderTint` inherit the active sheet's OKLCH hue with `HarmonizePageAccent` preventing accent clashes.

## [0.4.0-beta.4] - 2026-12-24

*Public Beta — Developed with AI assistance.*

### Fixed
- **P2P Reconnect Body-Block Restoration (`CrdtDocumentEngine.cs`, `CrdtWorkspaceBridge.cs`, `P2PCoordinator.cs` — P2P-02):**
  - Added `CrdtDocumentEngine.ForgetSection(sectionPageId)` to clear `_seenOps`, `_opLog`, `_blocks`, `_pageMeta`, `_dbProperties`, `_dbCells`, and `_comments` for explicitly disconnected or revoked remote sections, wired into `P2PCoordinator.DisconnectFromSectionAsync`, `KickRevoke`, and `CrdtWorkspaceBridge.OnSectionDisconnected` (with fast-reconnect race guard), ensuring subsequent reconnects fully materialize all body blocks and metadata instead of dropping snapshot ops as duplicates.
- **Live Windows Typing Sync Without `LostFocus` (`DispatcherQueueSaveScheduler.cs`, `SyncContextSaveScheduler.cs`, `App.xaml.cs`, `MainViewModel.cs`, `PageEditorView.xaml.cs` — P2P-03):**
  - Added WinUI 3 `DispatcherQueueSaveScheduler` and `DispatchSaveScheduler` so `MainViewModel` passes an explicit `DispatcherQueue`-backed save scheduler and UI dispatcher from `App.OnLaunched` (instead of falling back to `ManualSaveScheduler` when `SynchronizationContext.Current` is `null`).
  - Wired `PageEditorView.Editor_PendingChanged` to a short live debounce timer (`250 ms` on shared/remote P2P pages, `350 ms` locally) so text edits auto-save and stream to CRDT peers while typing without waiting for `LostFocus`.
- **Cross-Platform TLS SNI & Self-Connection Protection (`P2PTransport.cs`, `P2PCoordinator.cs`, `P2PViewModel.cs` — P2P-04, P2P-08):**
  - Switched TLS SNI and ephemeral X.509 certificate CN + SAN DNS from single-label `"Skalda-P2P"` to RFC 6066-compliant multi-label FQDN **`"skalda.p2p.local"`** (`P2PTransportHost.TlsSniHost`), matching Android Conscrypt/BoringSSL 1:1.
  - Strictly rejected self-handshakes, self-invites, and mismatched peer Ed25519 fingerprints on both client and server.
- **Explicit `ShareInvite` Decline Feedback & `ApprovedPeers` Revocation (`P2PProtocol.cs`, `P2PModels.cs`, `P2PCoordinator.cs`, `P2PViewModel.cs`, `ShareDialog.cs`, `Strings/*.json` — P2P-05):**
  - Declining an incoming `ShareInvite` now sends a declined `ShareInviteAck` (`accepted: false`, `status: "declined"`) back to the host, which immediately revokes the peer's Ed25519 fingerprint from `ApprovedPeers` and displays a localized decline status (`p2p.inviteDeclined`, all 12 languages) in `ShareDialog`.
- **Per-Section Presence Isolation & Stale Access Dialog Guard (`P2PCoordinator.cs`, `P2PViewModel.cs`, `MainWindow.xaml.cs` — P2P-06, P2P-07):**
  - Scoped `_presenceByPeer` and `RemovePeerPresenceIfNoLiveSession` strictly to `(PeerId, SectionPageId)` so disconnecting one of multiple active sessions with the same peer clears Presence only on the closed section.
  - Re-verified `IsPendingRequestActive(req.RequestId)` before, inside, and after `DialogService.RunExclusiveAsync` in `MainWindow.xaml.cs` so access requests already resolved in `ShareDialog` never pop up stale modal dialogs afterward.
- **P2P Dialog Layout, Non-Overlapping Block Presence Badge & Atomic Tab Cover Contrast (`ShareDialog.cs`, `MainWindow.xaml.cs`, `BlockView.xaml`, `BlockView.xaml.cs`, `MainWindow.TabCover.cs`, `Strings/*.json` — P2P-09):**
  - Stacked firewall InfoBar actions cleanly, widened `ShareDialogNearbyButton` column with ellipsis-safe tooltips, tightened Russian/French `p2p.allowEdit` / `p2p.shareNearby` labels, and expanded incoming request `ContentDialog` width (`480–580 DIP`) to eliminate text clipping.
  - Moved `BlockView`'s `PresenceAuthorBadge` into a dedicated zero-height-when-hidden top row (`Row 0`) above block content (`Row 1`) so live author badges never overlap first-line text.
  - Deferred `MainWindow.TabCover` photo-cover text contrast switch until `BitmapImage.ImageOpened` finishes decoding, revealing the cover image and contrast-adapted text atomically in the same frame without dark-on-dark flicker.

## [0.4.0-beta.3] - 2026-12-24

*Public Beta — Developed with AI assistance.*

### Security & Reliability
- **Fail-Closed P2P Admission, Subtree Authorization & Asset Isolation (`P2PCoordinator.cs`, `MdnsPeerDiscovery.cs`, `P2PChunkSyncService.cs`, `P2PTransport.cs`):**
  - Removed Active Directory domain (`dom=`) broadcast from unauthenticated LAN mDNS TXT packets and enforced fail-closed domain attestation (`DomainAttestationVerifier`) for `AdDomainOrGroup` auto-admission.
  - Enforced strict section-subtree, `IncludeSubpages=false`, private-page/block, and authenticated peer-author verification across `CrdtOperations`, `CrdtSnapshotRequest`/`Response`, `SectionForkRequest`, `ChunkManifestRequest`, and `ChunkDataRequest`, plus non-blank TLS certificate thumbprint validation.
  - Authorized `ChunkManifestRequest` / `ChunkDataRequest` exclusively against asset hashes referenced by the session's shared section, capped incoming assets (`128 MiB` / `4096` chunks / cumulative written-byte verification), and sanitized file extensions on send and receive.
  - Fixed socket/stream leaks on rejected TLS handshakes, multi-NIC mDNS `IP_MULTICAST_IF` broadcast & ephemeral fallback binding, case-insensitive peer maps, and fast-fail `RequestAsync` / `_sendGate` disposal teardown.
- **CRDT Convergence, Ordered Queues & Workspace Bridge Integrity (`CrdtDocumentEngine.cs`, `CrdtWorkspaceBridge.cs`, `P2PCoordinator.cs`, `P2PForkService.cs`, `Comments.cs`):**
  - Split `BlockInsert` LWW clocks into independent `InsertClock`, `MoveClock`, and `TypeClock` registers, serialized `NextOpId()` / vector-clock snapshots under `_gate`, added `PageMetaUpdate` LWW convergence, and serialized per-connection inbound/outbound P2P traffic through bounded FIFO channels (eliminating post-connect presence overwrites and out-of-order replays).
  - Preserved relayed guest identity and host `Edit` access on `PresenceUpdate`, restricted presence broadcasts strictly to shared/remote sections, wrapped `CommitForkToWorkspace` in a SQLite transaction, topologically sorted incoming section trees, and cleared host `p2p_remote` tags.
- **Import Path-Traversal Protection, Storage Concurrency & Installer Integrity (`NotionImporter.cs`, `MarkdownImportService.cs`, `DatabaseTransferService.cs`, `AssetStore.cs`, `SmbNetworkStorageProvider.cs`, `Vault.cs`, `ExportPlan.cs`, `MarkdownExportService.cs`, `ZipLimits.cs`, `InstallerEngine.cs`):**
  - Blocked rooted, UNC, and `..` path traversal outside import roots and hardened ZIP extractors against backslash directory entries and integer overflow.
  - Synchronized `AssetStore.Import`/`CollectGarbage` under `Vault.SyncRoot`, serialized SMB sync under `_asyncSyncGate` with streaming SHA-256 and path containment checks, used atomic `.tmp` ZIP exports, and required mandatory SHA-256 verification for remote HTTP(S) downloads in `Skalda.Setup`.
  - Fixed `scripts/release-milestone.ps1` UTF-8 encoding for `CHANGELOG.md` and `dist/release-notes.md` (eliminating mojibake), `-p:Version` propagation, `-NoPublish` side-effect isolation, and PortableGit exit-code verification.

### Fixed
- **WinUI 3 Crash, Teardown, Dialog Serialization & Leak Fixes (`Motion.cs`, `MainViewModel.cs`, `MainWindow.xaml.cs`, `MainWindow.PageHost.cs`, `DialogService.cs`, `BlockView.xaml.cs`, `PageView.xaml.cs`, `DatabaseView.cs`, `OverlayScrollBar.cs`, `PhotoCropDialog.cs`):**
  - Fixed native WinUI Composition crash (`0xc000027b` / `Context: Translation`) in `Motion.HoverReveal` when animations are enabled by initializing `"Translation"` unconditionally before keyframe insertion; migrated static `Motion` element dictionaries to `ConditionalWeakTable` and guaranteed `ShrinkOut` completion callbacks on interruption.
  - Ordered P2P shutdown and callback teardown ahead of `Workspace.Dispose()` during profile switches and window close; deferred tab-eviction checks so drag-reordering keeps the active `PageView` alive; serialized all `ContentDialog` calls per `XamlRoot` via `DialogService`; detached timers/events in `BlockView`, `DatabaseView`, and `OverlayScrollBar`; and reset scroll/hover state synchronously on tab switch while auto-dismissing open flyouts.
- **Visual Polish, WCAG AA Contrast, Covers, Tabs & 12-Language Localization (`Toolbar.cs`, `RichTextBridge.cs`, `PageColorPicker.cs`, `CoverPicker.cs`, `MainWindow.Surface.cs`, `MainWindow.TabScroll.cs`, `MainWindow.TabCover.cs`, `PageView.xaml`, `PageView.xaml.cs`, `SettingsCard.cs`, `SettingsView.xaml.cs`, `ShareDialog.cs`, `BlockViewModel.cs`, `CollaborationViews.cs`, `Strings/*.json`):**
  - Fixed `Toolbar.Accent` and `AccentButtonStyle` foreground contrast by computing WCAG AA ink via `AdaptiveContrastEngine` against the actual rendered OS accent color (e.g., pure white ink on dark teal in Dark theme).
  - Adapted inline link/mention foreground color in `RichTextBridge` to WCAG AA against the active page surface (eliminating unreadable `#0000EE` in Dark theme).
  - Eliminated the `#000000` shadow-caster artifact behind `+` on scrolling narrow tab strips, lowered compact tab title cutoff (`78 DIP`) for readable titles with 9+ tabs, removed hover close-button layout shift, and fixed 0-byte/failed cover image fallback + synchronous cached bitmap dimensions.
  - Prevented `PageActionsPlate` from overlapping narrow `DatabaseView` headers (`col0Width < 640`), sized `PageColorPicker` / `CoverPicker` so all 4 cover swatch rows and custom-color expander fit cleanly without bottom-edge clipping, replaced raw glyphs with crisp vector `PathIcon`s (`+` on DB row properties, `smile` on comment reactions), preserved Zen theme `SettingsCard` styling across category switches, normalized code-language aliases (`csharp` → `c#`), reflected `--language` CLI overrides in Settings, and kept `ShareDialog` IP input stable during mDNS ticks.
  - Completed 12-language localization (`his.sigInvalid`, `db.openToSeeRows`, `db.thisDatabaseSuffix`, `db.moreCount`, updated URI/DB/license strings) and cleaned up all placeholder/test domain strings.

## [0.4.0-beta.2] - 2026-12-23

*Public Beta — Developed with AI assistance.*

### Added
- **Interactive Incoming Share Invitation Card (`MainWindow.xaml`, `MainWindow.xaml.cs`, `P2PCoordinator.cs`, `P2PViewModel.cs`):**
  - Auto-starts P2P host listener (`47820`) and multi-interface mDNS discovery on `MainWindow` load when signed into an authenticated profile so incoming invitations from Android and Windows peers arrive immediately without manually opening the P2P hub first.
  - Displays a floating notification card (`IncomingInviteCard`) on the UI thread showing `<Author> (<Device>) shares page "<Title>"` with one-click **Accept** (connects, syncs the section tree, and opens the shared page tab automatically) and **Decline** actions.
- **Real-Time SHA-256 Photo-Cover & Media-Asset P2P Sync (`AssetChunking.cs`, `P2PChunkSyncService.cs`, `CrdtWorkspaceBridge.cs`, `P2PCoordinator.cs`, `MainViewModel.cs`):**
  - Added bidirectional manifest compatibility between Android (`chunkHashes` compact array, 64 KB chunks) and Windows (`chunks` descriptor array, 256 KB chunks).
  - Automatically detects missing `asset:<sha256>` cover/icon and block attachment hashes on incoming `SectionTreeSync` and `CrdtOperations`, downloads verified chunks over the active P2P session in both directions (Guest ← Host and Host ← Guest), imports into `AssetStore` thread-safely, and reactively refreshes `CoverArea`, `PageView`, and tab spines on open tabs without reloading.
- **WebSocket Ping/Pong Heartbeat, VPN Drop Detection & Auto-Reconnect (`P2PTransport.cs`, `P2PCoordinator.cs`, `MdnsPeerDiscovery.cs`, `RailP2PFlyout.cs`, `PageView.xaml`):**
  - Enabled RFC 6455 WebSocket `KeepAliveInterval = 5 s` Ping and hard `13 s` Pong timeout with watchdog socket abort so silent network/VPN drops transition remote sections immediately from `Online` to `Reconnecting…` (and `Offline` after backoff) instead of leaving a stale "Online" status.
  - Added background exponential auto-reconnect (`2 s → 4 s → 8 s`), immediate reconnect wakeup upon receiving an mDNS announcement matching the peer's verified Ed25519 fingerprint (even across IP changes), and automatic `CrdtSnapshotRequest` + local delta resynchronization upon reconnect.
- **Live Block Presence Contour, Author/Device Pill & Timeout Cleanup (`BlockView.xaml`, `BlockViewModel.cs`, `PageEditorViewModel.cs`, `PageView.xaml`, `PageView.xaml.cs`, `P2PCoordinator.cs`):**
  - Rendered a visible colored accent border (`1.5 DIP`) + left stripe (`3.5 DIP`) and WCAG AA (`>= 4.5:1` via `AdaptiveContrastEngine`) author + device badge (`Name · Device`) on blocks actively edited from Android or another PC, paired with live participant avatars in `PageTopBar` and automatic clearing after `15 s` inactivity or heartbeat disconnect.

### Fixed
- **Windows ↔ Android Invite & Handshake Interoperability (`P2PTransport.cs`, `MdnsPeerDiscovery.cs`, `P2PModels.cs`, `P2PViewModel.cs`):**
  - Fixed TLS SNI (`TargetHost = "Skalda-P2P"` instead of raw IPv4 literal), case-insensitive 16/64-char Ed25519 fingerprint verification, bounded `CloseOutputAsync` WebSocket teardown when Android peers close without a Close echo, multi-NIC mDNS `224.0.0.251` multicast join across physical LAN adapters, and localized human-readable connection error messages (including active VPN tunnel hints) across all 12 languages.
- **Thread-Safe `CrdtWorkspaceBridge` Echo Suppression (`CrdtWorkspaceBridge.cs`, `Vault.cs`, `SqliteExtensions.cs`, `P2PChunkSyncService.cs`):**
  - Replaced shared cross-thread echo suppression with per-thread `[ThreadStatic]` tracking and unified re-entrant `Vault.SyncRoot` SQLite locking so concurrent background remote CRDT batches never drop local edits.

## [0.4.0-beta.1] - 2026-12-17

*Public Beta — Developed with AI assistance.*

### Fixed
- **SQLite Disposal Race on Profile Switch (`Vault.cs`, `Workspace.cs`, `AutoSaveCoordinator.cs`, `PageEditorViewModel.cs`, `PageTabViewModel.cs`, `MainViewModel.cs`, `App.xaml.cs`, `MainWindow.xaml.cs`):**
  - Eliminated `InvalidOperationException: ExecuteReader can only be called when the connection is open` during profile switches and window teardown.
  - Ordered `App.Reopen` and `MainWindow.Closed` to run `MainViewModel.PrepareForCloseOrSwitch` (`AutoSaveCoordinator.Shutdown("profile-switch")` synchronous flush while SQLite is still open, followed by deterministic `PageEditorViewModel.Detach()`) *before* UI teardown and `Vault.Dispose()`.
  - Guarded `PageEditorViewModel.FlushPending()`, `Commit()`, `CommitTitle()`, `SetMeta()`, `TextChanged()`, and `AutoSaveCoordinator` with thread-safe `Vault.IsOpen` / `IsDisposed` and `_detached` checks so delayed `LostFocus` / `Unloaded` events from tearing-down WinUI trees never touch a closed `SqliteConnection` (`ProfileSwitchAutoSaveRaceTests`).
- **Unpackaged Window Geometry Restoration (`Services/MonitorWorkAreaProvider.cs`, `MainWindow.xaml.cs`):**
  - Eliminated `INFO The window position was not restored: Требуемый класс отсутствует в ClassFactory` (`0x80040111`) caused by WinRT `DisplayArea.FindAll()` activation in unpackaged self-contained WinUI 3.
  - Replaced `DisplayArea` queries with pure Win32 `EnumDisplayMonitors` + `GetMonitorInfoW` (`MonitorWorkAreaProvider`) paired with `WindowGeometry.FitInto(...)` and `AppWindow.MoveAndResize(...)` across single- and multi-monitor setups.
- **`theme=system + backdrop=mica` Dark-OS Contrast & Whitish Shadow Halo (`Services/SystemThemeService.cs`, `Helpers/ThemeResolver.cs`, `MainWindow.xaml.cs`, `MainWindow.Appearance.cs`, `MainWindow.Surface.cs`, `Views/SettingsView.xaml.cs`, `Views/SettingsCard.cs`):**
  - Introduced `SystemThemeService` (`UISettings.GetColorValue(UIColorType.Background)` + live `UISettings.ColorValuesChanged`) as the single `ResolvedTheme` source of truth (`ElementTheme.Dark` or `ElementTheme.Light`), eliminating ambiguous `ElementTheme.Default` on collapsed `SettingsOverlay` subtrees that previously rendered light-gray `#B3FFFFFF` `SettingsCard` backgrounds under white text in `theme=system` on Dark OS (`WCAG AA >= 4.5:1` across all cards, `ComboBox`, `TextBox`, `NumberBox`, `ToggleSwitch`, and `LanguageList`).
  - Changed `ShadowReceiver` Composition shadow casters from white/page-colored `1.5 DIP`-inset sprites to pure black `#FF000000` sprites inset by `4.0–5.0 DIP` with pure black `#000000` `DropShadow`, removing the whitish/milky halo around `ContentSheet` on Dark Mica (`BetaStabilizationUiTests`).
- **4-Corner `10 DIP` `ContentSheet` Clipping (`MainWindow.Surface.cs`, `Views/PageView.xaml`, `Views/PageView.xaml.cs`, `Helpers/Bind.cs`):**
  - Fixed sharp dark/brown corner triangles protruding outside `ContentSheet`'s bottom-left, bottom-right, and covered top-left `10 DIP` rounded corners: replaced full-height `PageHost.Background` cover painting with top-only `296 DIP` `CoverTopCornerBacking`, inset shadow casters inside the `2.93 DIP` `10 DIP`-arc chord (`4.0–5.0 DIP`), and enforced 4-corner `10 DIP` Composition `RectangleClip` + `CornerRadius` across `PageHost`, `PageRoot`, `PageBody`, `CoverArea`, `PageBodySurfaceBacking`, `SheetSurface`, and `PaperClipHost` (`WorkspaceCornerAndTabFlushUiTests` 4-corner pixel suite).
- **Deterministic Workspace Tree Expansion & `SkaldaMotion` Self-Healing (`MainWindow.xaml`, `MainWindow.xaml.cs`, `MainWindow.Sidebar.cs`, `Helpers/Motion.cs`, `Helpers/Toolbar.cs`):**
  - Fixed subpages becoming invisible (`Opacity = 0` blank vertical gap under expanded `v` chevron) in `PagesTree`: removed `AddDeleteThemeTransition` from `TreeView`'s internal virtualized `TreeViewList` (which left recycled/interrupted `TreeViewItem` visuals stranded at `Opacity = 0`), added deterministic `EnsureTreeContainerVisible` (`Motion.ResetToRest` -> `Opacity = 1, Scale = 1, Translation = 0, Clip = null`) on `Loaded` / `ContainerContentChanging` / `Collapsed`, and added fast self-healing `150 ms` `Motion.TreeRowReveal` on user branch expansion (`BetaStabilizationUiTests`).
  - Hardened `Motion.HoverReveal`, `Motion.Present`, `SettingsView` category transitions, and `Toolbar.Shell` scale micro-feedback against rapid re-triggering.

### Changed
- **Promoted to Public Beta (`v0.4.0-beta.1`):** Updated `VERSION`, `Directory.Build.props`, `README.md`, `DESIGN_SYSTEM.md`, `scripts/release-milestone.ps1`, and the About screen (`about.stage`, `about.license`) across all 12 supported languages.

## [0.3.0-alpha.1] - 2026-12-17

*Public Alpha — Developed with AI assistance.*

### Added
- **Permanent Vertical `LeftActivityRail` (`48 DIP`) & `RailP2PFlyout` (`MainWindow.xaml`, `MainWindow.Sidebar.cs`, `Views/RailP2PFlyout.cs`):** Consolidated all 7 utility actions (Toggle Tree, Search `Ctrl+P`, Nearby/P2P with live active-session green indicator & quick flyout, Templates, Trash, Settings `Ctrl+,`, Profile/Avatar) onto one stationary `48 DIP` vertical tonal rail (`36×36 DIP` targets), freeing 100% of `WorkspaceTreePane` height for Favorites, the Workspace tree, and Shared over network.
- **Unified Windows 11 `SettingsCard` Layout & Live Calendar Formats (`Views/SettingsCard.cs`, `SettingsView.xaml`, `SettingsViewModel.cs`, `DatabaseViewModel.cs`, `DatabaseView.cs`):** Rebuilt all Settings sections with horizontal `SettingsCard` components, added `Open backup folder` in Storage & Backups, wired `WeekStart` and `Clock24` live to database Calendar views inside General & Language, and consolidated Settings to 6 100%-functional categories (removing unimplemented stub pages).
- **`SkaldaMotion` GPU Animation System (`MotionTokens.cs`, `Helpers/Motion.cs`):** Added unified `160–220 ms` cubic-bezier `(0.16, 1.0, 0.3, 1.0)` GPU transitions and timerless `Motion.HoverReveal` / `Motion.ContentSwitch` across cover actions, block `+`/`⋮⋮` gutters, tab `×` close buttons, `WorkspaceTreePane` collapse/expand, tab switches, and newly inserted blocks (respecting `UISettings.AnimationsEnabled`).
- **Lossless Notion Clipboard Paste (`ClipboardPasteParser.cs`, `PageEditorViewModel.cs`, `BlockView.xaml.cs`):** Added full Windows `CF_HTML` (UTF-8 byte-offset fragment extraction preventing Cyrillic/Unicode truncation) + `CF_UNICODETEXT` cross-verified fallback parser preserving headings, paragraphs, `<br>`, nested `<ul>`/`<ol>` lists, checkboxes, quotes, code blocks with language, nested `<div>` wrappers, inline bold/italic/underline/strike/code/links, and atomic Undo/Redo (`NotionClipboardPasteTests`, `NotionPasteEditorTests`).
- **Human-First 2-Click P2P UX & Android Protocol Parity (`ShareDialog.cs`, `RailP2PFlyout.cs`, `P2PCoordinator.cs`, `MdnsPeerDiscovery.cs`, `P2PNetwork.cs`, `P2PViewModel.cs`):**
  - Unified default port `47820`, added `ShareInvite (60)` / `ShareInviteAck (61)` wire messages, `dev=` and `titles=` mDNS TXT records, immediate PTR query replies, automatic empty-`SectionPageId` resolution on host, and live network-change / VPN tunnel filtering with a user-friendly VPN LAN hint.
  - Added Auto-Ready P2P host + mDNS startup on opening Share/Nearby, 1-click nearby device invitations and 1-click join for shared pages, Page/Branch + Edit-together/View-only pills, QR code + Windows Nearby Share row, and collapsed-by-default IP fallback accordion.
  - Localized all 45 new strings across all 12 supported languages (`LocalizationCompletenessTests`).
- **Automated Regression Audits (`EveryButtonActionAuditTests.cs`, `CrossPlatformP2PParityTests.cs`):** Added end-to-end button action verification across shell/editor/page/database/settings/trash controls plus static XAML button wiring audit and cross-platform Android wire-contract parity E2E tests.

### Changed
- **2-Tier Floating Card Stack Elevation (`MainWindow.Surface.cs`, `MainWindow.xaml`):** Upgraded Tier-1 workspace levitation to a 2-layer Composition `DropShadow` (`Blur = 34` ambient + `Blur = 26` key) hosted in `ShellLayer` so left elevation fades smoothly across the `8 DIP` `ShellOuterGap` corridor without sharp cutoff or rail bleed, and added Tier-2 directional contact occlusion on background inactive tab spines (`InactiveTabOcclusionLayer` + seamless `TabTailHost` gradient continuation).
- **Readable Tonal Shell Plates & `1 DIP` Rim (`AdaptiveContrastEngine.cs`, `MainWindow.Appearance.cs`, `PageView.xaml.cs`):** Strengthened hue-preserving OKLCH lightness separation on `LeftActivityRail`, `TitleRightPlate`, and `PageActionsPlate` and added a `1 DIP` tonal border (`alpha ~ 0.106–0.12`).
- **Off-by-Default `1×1 px` Micro-Grain (`PaperTexture.cs`, `PaperLayer.cs`, `ColorWheel.cs`, `AppSettings.cs`):** Disabled paper/grain noise by default (`false` / `0.0`) and replaced coarse pulp/fibre noise with seamless high-frequency `1×1 px` monochrome micro-grain capped strictly at `1.5–3%` opacity.

### Fixed
- **Editor `+` Block Insert Button (`BlockView.xaml`, `BlockView.xaml.cs`, `PageEditorView.xaml.cs`, `PageEditorViewModel.cs`, `Helpers/Motion.cs`):** Fixed non-interactive `HoverPlate` stealing hit-tests via `Motion.HoverReveal(isInteractive: false)`, eliminated composition-only `Translation` hit-test drift on interactive `Gutter`/`PageActionsGrid`, preserved gutter visibility while `PlusButton.IsPressed`, guarded read-only pages, and ordered focus + `FillPicker` + `PickerPopup` anchoring on the newly inserted block so clicking `+` reliably inserts a block below, plays `Motion.ContentSwitch`, focuses input, and opens the slash picker right below it.
- **Zero White Corner Fringe Under Colored/Image Covers (`MainWindow.Surface.cs`, `PageView.xaml`, `PageView.xaml.cs`):** Matched `PageHost.Background` to the cover's opaque top-edge tone (`ComputeCoverBackingColor`) and started `PageBodySurfaceBacking` strictly below the cover (`Y = 264 DIP`), eliminating `1–2 px` white anti-aliasing pixels on `ContentSheet`'s `10 DIP` top-left rounded arc under an inactive first tab.
- **Populated Windows Firewall Card & Collapsible Advanced Network Settings (`P2PViewModel.cs`, `SettingsView.xaml`):** `FirewallStatusCard` in LAN Collaboration now always displays live OS firewall status and working UAC shield / Copy admin parameters buttons on open (without probing firewall at cold app startup), aligns `DeviceName`, and groups TCP port (`47820` default) and direct `IP:Port` connect inside `AdvancedNetworkExpander`.

## [0.2.3-alpha.1] - 2026-12-08

*Public Alpha — Developed with AI assistance.*

### Fixed
- **Index Card Stack Tab & `ContentSheet` Physics (`MainWindow.xaml`, `MainWindow.Surface.cs`, `MainWindow.TabCover.cs`):**
  - Established strict `WorkArea` Z-order (`ShadowReceiver = 0` < `PageTabs = 1` < opaque `PageHost` / `EmptyPageSurface = 2` < `TabPaper = 3`) with horizontal clipping of `PageTabs` to `[0, WorkArea.ActualWidth]`.
  - Added a `+16 DIP` downward GPU Composition `SpriteVisual` tail (`TabTailHost` / `TabTailHeight = 16` > `ShellCornerRadius = 10`) on every tab spine behind opaque `PageHost` (preserving exact `52 DIP` XAML/UIA hit-test bounds, syncing solid/palette/Zen/cover colors, and avoiding double-blending on translucent tabs).
  - Eliminated the gray window-backdrop gap in the `10×10 DIP` top-left rounded corner pocket when Tab 0 is inactive, guaranteed zero tail bleed-through inside `ContentSheet`, and eliminated the `1–2 px` left-edge overhang (`ΔX = 0 px`) by zeroing `TabViewItem.Margin`, `TabContainerGrid` / `TabScrollViewerStyle` `LeftBottomBorderLine` elements, and `ScrollViewer` / `ScrollContentPresenter` leading insets.
- **Pixel Verification & Design System (`WorkspaceCornerAndTabFlushUiTests.cs`, `DESIGN_SYSTEM.md`):** Tightened left-seam verification to strict `|TabLeftPixelX - SheetLeftPixelX| == 0 px`, added pixel checks for the `10×10` corner pocket (Light, Dark, and colored Dark Zen themes) and zero bleed-through at `Y = SheetTop + 8 DIP`, and documented the Index Card Stack invariant in `DESIGN_SYSTEM.md`.

## [0.2.2-alpha.1] - 2026-12-08

*Public Alpha — Developed with AI assistance.*

### Changed
- **Monolithic Shell, 3-Layer Z-Order & Unified `10 DIP` Corners (`MainWindow.xaml`, `MainWindow.Sidebar.cs`, `CoverGeometry.cs`):** Consolidated `SidebarRoot` into a 3-row container inside Layer 1 (`ShellLayer`) strictly beneath Layer 2 (`OverlayHost` / Settings / Search / Trash), unified `ShellCornerRadius = 10 DIP` with concentric `ShellInnerCornerRadius = 6 DIP` (`4 DIP` plate padding), and eliminated collapsed-rail button protrusion and Settings overlap.
- **Tonal OKLCH Shell Button Plates (`AdaptiveContrastEngine.ComputeTonalShellPlate`, `MainWindow.Appearance.cs`):** Replaced static gray plates with hue-preserving OKLCH tonal plates (~68% translucent, 100% opaque when `DisableTransparency` is on) harmonized with active themes/gradients and floating compact sidebars, guaranteeing WCAG AA (`>= 4.5:1`) ink contrast.
- **Custom Monolithic `TabViewItem` Template & Synchronous `ΔX = 0 px` Seam (`MainWindow.xaml`, `MainWindow.Surface.cs`, `MainWindow.TabScroll.cs`):** Replaced WinUI's `SelectedBackgroundPath` with a single rounded `TabContainer` spine (`10,10,0,0`) + GPU Composition clip and synchronous pre-frame-1 `TabScrollViewer` initialization—removing sharp corner triangles, startup jump, and inactive-tab color drift.
- **Responsive Database View Bar & Settings Polish (`ResponsiveDatabaseToolbar.cs`, `SettingsView.xaml`, `Helpers/WrapPanel.cs`):** Prevented view-button label clipping on narrow windows, hid empty language checkmark indicators in Settings, and kept `CollabSwitch` visible (disabled) in anonymous sessions while preserving strict anonymous P2P prohibition.

### Fixed
- **Paper Texture Composition Clip Crash (`PaperLayer.cs`):** Prevented WinUI 3 `0x80004002` (`E_NOINTERFACE`) fail-fast when `paperTexture` is enabled by never mixing XAML `UIElement.Clip` with Composition `visual.Clip` on `TabPaper`.
- **P2P Real-Network CRDT & Session Races (`P2PCoordinator.cs`, `CrdtWorkspaceBridge.cs`, `Vault.cs`):** Added outgoing-session registration barrier (`_pendingOutgoingSessions`) so initial CRDT snapshots arriving right after `AccessDecision` are never dropped, synchronized `CrdtWorkspaceBridge` writes through `Vault.InTransaction` (`SyncRoot`), and included `change.Pages` in `OnWorkspaceChanged` so `SetPageMeta` title/icon/cover edits propagate immediately.

## [0.2.1-alpha.1] - 2026-11-29

*Public Alpha — Developed with AI assistance.*

### Fixed
- **P2P Profile Authorization:** `IdentityViewModel.Reload()` and `MainViewModel.SyncP2PAuthor()` now push the active `AuthorInfo` (including Ed25519 keys for any local or domain profile) immediately into `P2PCoordinator` without requiring an app restart, and `ShareDialog` automatically unlocks/reopens after signing in from the dialog.
- **ShareDialog Title:** `MainViewModel.RequestShareSection` now reads `pages.title` via `Workspace.Blocks.GetPageMeta(targetId)?.Title` instead of empty `blocks.content`, displaying the actual page name instead of "Untitled".
- **Borderless `ContentSheet` & Flush First Tab (`ΔX = 0`):** Removed `SheetRimHost`/`SheetRimPath`/`UpdateSheetRim`, enforced `BorderThickness="0"` and `BorderBrush="Transparent"` across `_sheet`, `ContentSheet`, `SheetSurface`, `CoverArea`, and `PageRoot` (updated `DESIGN_SYSTEM.md`), and aligned `TabViewSelectedItemHeaderMargin` (`-4,0,-1,0`) with the `X=4` clip on `SelectedBackgroundPath` so the leftmost tab sits strictly flush (`<= 0.5 DIP`).

### Added
- **Wi-Fi / Hotspot / QR / Windows Nearby Share:** Added `P2PNetworkInterfaceHelper` (ranking Wi-Fi, Ethernet, and Mobile Hotspot IPv4 addresses while filtering virtual adapters), clean-room `QrCodeEncoder` + `QrCodeView` (`skalda-p2p://connect?...` URIs), and `WindowsShareService` (`IDataTransferManagerInterop`) for native Windows Share / Nearby Share of `.skalda.zip` packages.
- **Live Bidirectional CRDT & Google Docs Presence:** Wired `CrdtWorkspaceBridge` (`Workspace ↔ CrdtDocumentEngine ↔ P2PTransport`) without echo loops, plus interactive `PresenceAvatars` (click to scroll to peer's block) and live colored block accent + caret flag in `BlockView`.
- **Remote Pages & "Save Local Copy":** Added the separate **Shared over network** sidebar section, network indicator on remote tabs, `RemotePageBanner` with strict read-only enforcement, and `SaveRemoteCopyDialog` + `P2PForkService` (lossless page/branch snapshot, SHA-256 chunk download, `skalda://page/<id>` link remapping, autonomous offline copy).
- **Real Two-Node E2E Suite (`P2PRealNetworkE2ETests`):** Verified local profile P2P auth, real TCP/TLS/WebSocket/Ed25519 handshake, bidirectional CRDT + Presence, `ReadOnly` rejection + `SaveLocalCopy` offline autonomy, and `Kick/Revoke`.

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
