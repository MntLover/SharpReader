# Code map

A file-level index for people and AI agents. Read this first, then open only
the two or three files a task actually needs. Design rationale lives in
[modular-architecture.md](modular-architecture.md); platform notes live in
[cross-platform.md](cross-platform.md) and [ios-native-frontend.md](ios-native-frontend.md).

## Repository layout

| Path | Contents |
| --- | --- |
| `src/Libzora.Core/` | Domain models and platform contracts. No UI, no I/O. |
| `src/Libzora.Layout/` | EPUB parsing (`IO/`), CSS hints (`MicroCss`), pagination and text composition. |
| `src/Libzora.Infrastructure/` | SQLite library, S3/WebDAV sync, backups, device scanning, networking. |
| `src/Libzora.Application/` | Application services and TTS coordination (`Libzora.ApplicationServices`). |
| `src/Libzora.Reader/` | Reader host adapters (`NativeReaderHost`, `NativePdfReaderHost`). |
| `src/Libzora.App/` | Avalonia desktop UI. `MainWindow` is split into partial files (below). |
| `src/Libzora.Desktop.{Windows,MacOS,Linux}/` | Desktop heads: composition root, platform wiring, packaging. |
| `src/Libzora.Mobile/` | Shared mobile logic used by every mobile head. |
| `src/Libzora.Mobile.iOS/` | SwiftUI native frontend plus the C# bridge (`NativeUI/`, `IOSNativeFrontend.*.cs`). |
| `src/Libzora.Mobile.Android/`, `src/Libzora.Mobile.Desktop/` | Other mobile heads. |
| `src/Libzora.Widgets/` | Home-screen / desktop widget rendering. |
| `src/Libzora.Platform.{Common,Windows,MacOS,Linux}/` | Platform services behind Core contracts. |
| `src/Libzora.AccountServer/`, `src/Libzora.McpServer/` | Account service and MCP server. |
| `src/Libzora.Tts.Sherpa/` | Local TTS engine. |
| `tests/` | xUnit suites, iOS logic/UI tests, script tests. |
| `docs/` | Design notes and operational guides. |
| `plugins/` | Sandboxed plugin sources shipped with the desktop app. |
| `scripts/`, `installer/`, `website/` | Build tooling, packaging, public site. |

Simplified reference direction (consumer → dependency):
`Desktop.* → App → Reader → Application → Infrastructure → Layout → Core`.
Projects can reference multiple lower layers directly; the mobile heads reference
`Mobile`, which references `Reader`, `Application`, `Infrastructure`, `Layout`,
and `Core`. See the `.csproj` files for the exact dependency graph.
`Application` must never reference Avalonia, `App`, or a desktop platform
assembly; a regression test enforces this.

## Localization

Every shipped language has its own file; there is no shared multi-language blob.

| Surface | Files |
| --- | --- |
| Shared desktop catalogs | `src/Libzora.App/Resources/Strings.<language>.axaml` — Simplified Chinese is the source, English is maintained by hand, and the other languages are generated. |
| Shared text boundary | `src/Libzora.Core/UiText.cs` — supported language list, system detection, normalization, `Get`/`Localize`. `src/Libzora.App/Localization/UiLanguageService.cs` swaps the Avalonia resource dictionary. |
| Desktop language pickers | `src/Libzora.App/MainWindow.Language.cs`, `MainWindow.axaml` (settings and onboarding). `LocalizedComboBox.cs` re-reads closed selector labels after a catalog swap because Avalonia snapshots the selected item's content. |
| iOS / Android | `src/Libzora.Mobile/Localization/Strings.<language>.json` plus `MobileUiTextCatalog.cs`; the native Swift frontend also loads the shared `.axaml` catalogs. |
| Website | `website/i18n/<language>.json`, loaded by `app.js`; `website/legal.js` switches the legal-page articles. |

Regeneration and validation:

```bash
python3 scripts/generate-desktop-localization.py   # desktop-only; zh-Hant needs `pip install zhconv`
python3 scripts/desktop-localization/auto-translate.py   # batched desktop translation; --merge-only writes maps
python3 scripts/auto-translate-website.py          # batched website translation
python3 scripts/auto-translate-legal.py --page privacy --language de-DE
python3 scripts/check-ios-localization.py
python3 scripts/check-desktop-localization.py
python3 scripts/check-website-localization.py
```

`scripts/desktop-localization/Strings.<language>.json` holds desktop-only
translations keyed by the Chinese source; edit those files, then regenerate.

## Desktop `MainWindow`

`MainWindow` is one partial class spread across files grouped by feature. Name
pattern: `MainWindow.<Area><Aspect>.cs`.

### Shell layout

`MainWindow.axaml` is a two-column shell: `LibrarySidebar` (left navigation)
and `PageHost` (right-hand pages). Every page (`LibraryWorkspace`, `DevicePage`,
`DeviceResourcePage`, `ReadingMaterialsPage`, `ReadingDashboardPage`,
`SettingsPage`, `AccountCenterHost`) still declares `Grid.Column="1"`;
`PageHost` keeps that declaration and reserves its first column at zero width.
`ShellOverlayHost` is the outer overlay grid that owns onboarding, the zen
controls popup and the reader transition layers.

The reader runs in its own top-level window (`ReaderWindow`). Its visual tree
stays in `MainWindow.axaml` so the shelf transitions keep working:
`EnterReaderWindow` re-parents `ReaderThemeScope` into `ReaderContentHost`
after the opening animation, and `MoveReaderSurfaceToShell` puts it back before
the closing animation. Use `ReaderChromeWindow` / `ReaderTopLevel` for window
chrome, focus, clipboard and scaling so they follow the active window.

### Reader

| File | Responsibility |
| --- | --- |
| `MainWindow.Reader.cs`, `MainWindow.Reader.*.cs` | Reader window assembly, chapters, hosts and shared lifecycle. |
| `ReaderWindow.axaml`, `ReaderWindow.axaml.cs` | Independent reader window: content host, self-drawn Windows/Linux caption row, macOS native traffic lights, edge resizing, and close forwarding to `MainWindow`. |
| `MainWindow.ReaderWindow.cs` | Moves the reader surface and zen popup between `MainWindow` and `ReaderWindow`, routes keys/activation, and exposes `ReaderChromeWindow` / `ReaderTopLevel`. |
| `MainWindow.ReaderInteraction.cs` | Reader state, records, small shared helpers. |
| `MainWindow.ReaderScripts*.cs` | JavaScript injected into the reader document (core, vertical, debug). |
| `MainWindow.ReaderHostSetup.cs` | Host/surface configuration, bundled fonts. |
| `MainWindow.ReaderContentExtraction.cs` | Static XHTML walking, footnotes, plain text. |
| `MainWindow.ReaderLayout.cs` | Layout application, scroll state, diagnostics. |
| `MainWindow.ReaderTocNavigation*.cs` | TOC navigation, locations, annotations, in-page search. |
| `MainWindow.ReaderToc.cs`, `MainWindow.ReaderToc.*.cs` | TOC panel (layout, rows, compact mode, markers, scroll bar). |
| `MainWindow.ReaderPaging.cs` | Page turns, continuous scroll, transitions. |
| `MainWindow.ReaderOpenTransition.cs` | Cover lift + paper crossfade reader open/close transitions. |
| `MainWindow.ReaderPageStats.cs` | Page counts, position, progress. |
| `MainWindow.ReaderToolbar.cs` | Toolbar menus (flow, animation, bookmarks). |
| `MainWindow.ReaderZenMode.cs` | Zen mode and window chrome; targets `ReaderChromeWindow` so fullscreen/native style changes follow the reader window. |
| `MainWindow.ReaderSelectionPopup.cs` | Selection action bar. |
| `MainWindow.ReaderHighlightPalette.cs` | Annotation inline underline style, color swatch palette, and card converters. |
| `MainWindow.ReaderImageZoom.cs` | Double-click illustration lightbox and zoom/pan overlay. |
| `MainWindow.ReaderFootnotes.cs`, `ReaderAnnotationCardLayout.cs` | Footnote/annotation popovers and hover card layout math. |
| `MainWindow.ReaderBridge.cs` | WebView bridge message dispatch. |
| `MainWindow.ReaderFeatures*.cs` | Shortcuts, PDF navigation, tabs, bookmarks, whole-book search, progress slider and layout panel. |
| `MainWindow.axaml` (reader settings Popup), `MainWindow.ReaderFeaturesLayout.cs`, `ReaderAppearanceStyles.axaml` | Fixed top-right close and bottom reset; frequent typography first, always-created advanced typography in a collapsed expander. Preserve the shared prose/PDF/manga visibility boundary and preference autosave. UI regressions: `tests/Libzora.App.Tests/ReaderSettingsPanelTests.cs` (Slow). |
| `MainWindow.ReaderManga.cs` | Desktop manga mode detection, per-book preferences, direction/spread/crop/black-canvas controls. |
| `MainWindow.ReaderAi*.cs` | Embedding models, assistant panel, provider settings, chat and context building. |
| `MainWindow.ReaderTts*.cs` | TTS navigation, controls, floating panel, model management and playback. |
| `MainWindow.KreaderValidation*.cs` | Debug-only Kreader validation and layout diagnostics. |
| `MainWindow.ReaderLinuxTextFallback*.cs`, `ReaderLinuxTextFallbackVerticalPage*.cs` | Linux plain-text fallback surface (render, paging, content, vertical page, input). |
| `MainWindow.ReaderNavigation.cs` | Return-to-library navigation and native menus. |
| `MainWindow.ReaderSeries.cs` | In-reader series volume switcher menu and end-of-book next-volume prompt. |

### Stage 3 (devices, dashboard, settings)

| File | Responsibility |
| --- | --- |
| `MainWindow.Stage3.cs` | Page switching, task spinners, toasts. |
| `MainWindow.Stage3Devices.cs` | Device discovery, connection state, caches. |
| `MainWindow.Stage3DeviceBooks.cs` | Device book list, selection, filtering, paging. Device list rows reuse the computer library's `bookRow` / `flatRow` styles in `App.axaml`: no per-row separators, rectangular hover/selection fill with unchanged text styling, and plain-click front-volume selection. Both lists keep a single higher-contrast rule fixed at the viewport bottom in list view. Regressions: `LibraryRowInteractionTests.cs`, `KindleLibraryLayoutTests.cs`. |
| `MainWindow.Stage3DeviceTransfer*.cs` | Send books to Kindle over USB or email. |
| `MainWindow.Stage3DeviceExport.cs` | Export and delete device books; batch imports keep one aggregate progress/result task rather than per-book history rows (`DeviceBatchImportTaskTests.cs`). |
| `MainWindow.KindleAnnotationSync.cs` | Kindle USB highlights, notes and bookmarks sync UI. |
| `MainWindow.KindleFullSync.cs` | Unified Kindle USB two-way sync, rechecking bookmarks/highlights/notes for newly shared books after transfer. |
| `MainWindow.KindleDiffDetails.cs` | Per-book Kindle sync difference details overlay shown from annotation and two-way sync confirmation prompts. |
| `MainWindow.Stage3ReadingMaterials.cs`, `.Actions.cs`, `.Kindle.cs`, `.Projection.cs`, `.BookDeletion.cs` | Collected highlights, bookmarks and notes; source/type filtering, proven dual-source display merging with selectable underlying records and distinct source badges, delete/export actions, coalesced page loads, cancellable Kindle text reads and version-checked persisted clipping reuse. Book headers use a quiet NotesHairline bottom rule (no rectangular fill) that switches to NotesEmphasis while the pointer is anywhere in the group or the row is selected, with hover cleared on scroll and page leave, and reuse `LibraryRowText_LayoutUpdated` ellipsis tooltips; explicit book deletion uses `SqliteBookLibraryService.Deletion.cs` to permanently clear related reading data in the same trash transaction while keeping ordinary shelf deletion unchanged. |
| `MainWindow.Stage3DeviceResources.cs` | Device fonts and dictionaries. |
| `MainWindow.Stage3Dashboard.cs` | Reading dashboard, diagnostics, library trash. |
| `MainWindow.Stage3ReaderAiSettings.cs` | Reader AI settings. |
| `MainWindow.Stage3SettingsS3*.cs` | S3 settings, connection profiles, local change tracking, sync runs. |
| `MainWindow.Stage3SettingsApp.cs` | Language, Calibre detection, autosave. |
| `MainWindow.Settings.Proxy.cs`, `Libzora.Infrastructure/ProxyConnectivityService.cs` | Desktop `NetworkProxyBox` auto-check 3 seconds after typing stops, settings-save boundary, cancellable HTTPS probe, progress/result capsules and stale-result guards. Keep the existing persisted `Translation.GoogleProxyAddress` key compatible with old settings. |
| `MainWindow.Stage3SettingsResources.cs` | Local font/dictionary management; About opens the built-in legal viewer. |
| `MainWindow.Stage3SettingsPersist.cs` | Settings read/save and data-root migration. |
| `MainWindow.Stage3Backup.cs` | Encrypted backup export/import. |
| `MainWindow.Settings.Storage.cs`, `StorageUsageService.cs` (Infrastructure) | Active-region storage breakdown and guarded reader-cache/log cleanup. |
| `Stage3*ViewModels.cs`, `KindleBookCardViewModel.cs` | Device-side view models. |

### Library and window shell

| File | Responsibility |
| --- | --- |
| `MainWindow.axaml.cs` | Window construction, shared fields and constants. |
| `MainWindow.LibraryChrome.cs` | Icon, auto-hide scrollbars, chrome helpers. |
| `MainWindow.LibraryLifecycle.cs` | Initialisation, window events, cross-process DB watcher. |
| `MainWindow.LibraryView.cs` | Filters, UI refresh, book-card visual lifetime. |
| `MainWindow.LibraryTextToolTips.cs` | Computer-list title/author display flattens metadata whitespace; tooltips retain the original text and follow the arranged ellipsis after resize. Description tooltips bind the full description. Regressions: `LibraryTextToolTipTests.cs`. |
| `MainWindow.LibrarySelection.cs` | Selection, detail-pane animation, refresh. |
| `MainWindow.LibraryImport.cs` | File/folder import, format selection, conflicts. |
| `MainWindow.LibraryActions.cs` | Drag and drop, open, delete, rename. |
| `MainWindow.BookContextMenu.cs`, `MainWindow.BookContextMenu.Series.cs` | Context menu construction for single books and stacked series. |
| `MainWindow.BookMutations.cs`, `MainWindow.BookMutations.Series.cs`, `MainWindow.BookMutations.Batch.cs` | Favourite, reading status, collections, conversion, series management and batch metadata edits. |
| `MainWindow.LibraryDialogs.cs` | Confirmation, message and collection overlays. |
| `MainWindow.LibraryFiltering.cs` | Search, filters, view mode, pagination. |
| `MainWindow.LibrarySeries.cs`, `MainWindow.LibrarySeries.Selection.cs`, `MainWindow.LibrarySeries.Scroll.cs` | Series stack expansion, partial multi-select, keyboard navigation, horizontal drag/overscroll bounce, and front-volume promotion on the computer and device shelves. |
| `MainWindow.BookInteractions*.cs` | Card/grid pointer handling, rubber band, collection drag, detail actions. Shelf marquee starts include the blank top margin below toolbar/filters, not just row-aligned gutters (`LibraryMarqueeHitAreaTests.cs`). |
| `MainWindow.WindowChrome.cs` | Title bar, window-state animation, accessibility tooltips. |
| `MainWindow.Settings*.cs`, `MainWindow.Plugins.cs` | Settings page shell (expanders, search, persistence, Kindle email) and plugin UI. |
| `LibraryViewModel.cs`, `BookCardViewModel.cs`, `SeriesShelfProjection.cs`, `BulkObservableCollection.cs`, `BookCollectionFolderViewModel.cs` | Library view models and series shelf projection. |

### Reflection editor

`BookReflectionEditorSurface` is a partial class split by responsibility:

| File | Responsibility |
| --- | --- |
| `BookReflectionEditorSurface.cs` | State, markdown projection and loading. |
| `.Toolbar.cs` | Formatting toolbar and image action buttons. |
| `.Blocks.cs` | Block view construction. |
| `.Images.cs` | Image selection, resizing and replacement. |
| `.Editing.cs` | Text edits, keyboard handling, paste and block splitting. |
| `.BlockUpdate.cs` | Block refresh and selection toolbar state. |
| `.Formatting.cs` | Bold, links and citation insertion. |
| `.Dialogs.cs` | Owner window lookup and dialog chrome. |
| `.Media.cs` | Image insertion and link/alt prompts. |
| `.TextModel.cs` | Inline styles and markdown parsing. |
| `.Types.cs` | Nested view and block-state types. |

## Service layer partials

Large services are split by responsibility so one change opens one file:

| Service | Files |
| --- | --- |
| `S3SyncService.Database*.cs` | connection, snapshot, apply-remote (sync core), merge, dedupe, blobs, SQL, tombstones |
| `SqliteBookLibraryService.*.cs` | queries, import, mutations, trash, collections, file paths, readers, schema |
| `AccountService.cs`, `AccountService.Registration.cs` (Infrastructure), `AccountRegistration.cs` (Core), `AccountAvatarStore.cs` (Infrastructure) | Region/endpoint-bound two-step registration: begin/resend remain anonymous and transient; only confirmed, email-verified sessions are persisted. `SignInAsync(register: true)` fails closed against legacy immediate-registration servers. `AccountRegionPaths.cs` / `AccountSessionStore.cs` default missing or invalid selections to International without rewriting saved regions; `AccountAvatarStore.cs` persists device-local per-user tree avatars strictly isolated by region (`account-avatars.json`); regression coverage: `tests/Libzora.Tests/AccountRegionDefaultsTests.cs`, `tests/Libzora.Tests/AccountAvatarStoreTests.cs`. |
| `AccountCenterView.Registration.cs`, `AccountCenterView.Membership.cs`, `AccountCenterView.Avatar.cs`, `AccountAvatarCatalog.cs`, `AccountTreeAvatarView.cs`, `AccountTreeAvatarView.Species.cs` (desktop), `Mobile/Views/AccountPage.Registration.cs`, `NativeUI/NativeRegistrationPolicy.swift` / `NativeAccount.swift` | Registration form → eight-digit email code, expiry countdown, resend cooldown and return-to-edit; desktop account center also renders centered tier placeholders and a 12-tree local avatar picker (`AccountAvatarTests.cs`). Public registration remains off; Debug previews opt in with `LIBZORA_ENABLE_REGISTRATION=1` or iOS `--libzora-enable-registration`; Windows `LIBZORA_ACCOUNT_PREVIEW=1` bypasses the single-instance activation only in Debug, so launch from a fresh publish directory for isolated data. Real-server iOS tests require read-only `LIBZORA_TEST_OUTBOX_CHINA` / `LIBZORA_TEST_OUTBOX_INTERNATIONAL` directories and read only newly delivered JSON mail after submission. Tests: `AccountRegistrationTests.cs`, `AccountCenterRegistrationTests.cs`, `AccountRegistrationUiTests.cs`, `NativeRegistrationLogicTests.swift`, `NativeRegistrationTests.swift`; the native UI fixture `IOSNativeFrontend.RegistrationPreview.cs` is Debug-only and memory-only (`--libzora-test-registration`). |
| `ReaderDataService.*.cs` | annotations, layout, stats, durable completion/migration (`.Completion.cs`), index, embeddings, search |
| `ReadingTimeSlice.cs`, `ReadingActivityClock.cs` (Core), `ReadingTimeSyncTracker*.cs` | shared activity/listening clocks, UTC day splitting, accumulator and grow-only visual/listening counters, including backward-compatible listening migration |
| `EpubReaderPreparationService.*.cs` | toc, navigation, chapter titles, duplicate cover normalization, index cache, extraction, XML, sanitizer, footnote-container detection |
| `PluginBridge.*.cs` | dispatch, content, AI, network, decode |
| `EpubTranslationService.*.cs` | translate, retry, render, documents, text tools, cache, types |
| `PinyinBookService.*.cs` | generate, annotate, AI review, documents, cache, types |
| `TtsService.*.cs` | startup, control, run, pipeline, lifecycle |
| `KindleAnnotationSyncService*.cs`, `KindleAnnotationBookTextCache.cs`, `KindleAnnotationClippingTextResolver.cs`, `KindleBookTextService*.cs` | annotation reconciliation, exact-ID/point bookmark merging and repair (`.Bookmarks.cs`, `.BookmarkPositions.cs`), read-only exact-position matching for reading-material cards (`.ReadingMaterials.cs`), paragraph-bounded/image-safe bookmark anchors, shared bounded/single-flight text cache and exact-edition display reuse; write plans always read fresh text |
| `KindleDeviceIndex.cs`, `KindleScanCacheStore.cs`, `KindleAnnotationReadCache.cs` | cross-machine device-root metadata index (`libzora-index.json`), local device scan cache, and bounded read-only clipping/annotation database parse cache |
| `ReaderContentPosition*.cs` (Core), `ReaderContentPositionJson.cs` | page-independent text/image positions and backward-compatible original-text evidence, persisted without new database columns |
| `MtpKindleDeviceService.*.cs` | books, resources, annotations, scan, session |
| `LibzoraMcpTools.*.cs`, `McpToolCatalog.cs`, `McpSettingsReader.cs` + `McpResults.cs` | library, collections, content, devices, validation, pagination, dynamic permissions and result records |
| `McpRuntimeCoordinator.cs`, `McpProcessHost.cs`, `MainWindow.McpSettings.cs`, `MainWindow.McpRuntime.cs` | desktop-owned local HTTP MCP lifecycle, process health, settings and client configuration |
| `NativePdfReaderHost.*.cs` + `PdfReaderLayout.cs` | interaction, annotation callouts, search, rendering, pointer, layout, view, auto-crop, dark coloring |
| `NativeReaderHost.*.cs` | navigation, configuration, scrolling, bounded two-sided chapter previews, reversal/overflow-safe handoffs and committed-position guards (`.ContinuousScroll.cs`), annotations, search, content, page counts, layout, rendering, images, pointer, selection, capture |
| `NativeReaderChapterContentCache.cs`, `NativeReaderHost.CacheWarmup.cs` | Bounded in-memory LRU of font-independent ordinary chapter parses and a two-chapter resume/neighbor opening-window prewarm; only content-addressed EPUB roots, no expanded footnotes, and no cache pollution from whole-book pagination. |
| `NativeReaderHost.PaginatedPreload.cs` | iOS opt-in, host-local two-neighbor pagination window (16 MiB estimated retained budget): next opening prefix, previous complete layout, outgoing-layout reversal reuse, target-specific TOC/source/font identity, foreground adoption of matching workers and font-safe cancellation. No pixels or progress are cached. |
| `NativeReaderHost.ScrollRendering.cs`, `NativeReaderScrollTileCache.cs` | iOS opt-in, byte-bounded transparent text tiles composited at the exact live scroll offset; visual-only cache invalidation, adjacent-tile prewarming, and current-pixel snapshot fallback. |
| `NativeReaderHost.PaginatedRendering.cs`, `NativeReaderPagePixelCache.cs` | Desktop opt-in, current/adjacent prose page or spread pixels (three viewports, 32 MiB retained budget); 600 ms idle neighbour prepaint without changing progress, shared visual-revision invalidation and warm snapshot reuse. Large HiDPI frames, manga and scroll retain the original painter. Tests: `NativeReaderPagePixelCacheTests.cs`, `ReaderPaginatedPixelCacheTests.cs`. |
| `MobileReaderCacheWarmup.cs`, `MobileReaderWarmupCatalog.cs`, `IOSNativeFrontend.ReaderCacheWarmup.cs` | Versioned idle/import preparation across the local library and one-time system-font discovery, refilling a bounded deduplicated worker; recent-reading chapter windows only, paused/drained before foreground reading, cache clearing and restoration. |
| `XhtmlChapterLoader.*.cs` | flow, inline, blocks, footnotes, plain footnotes, external plain footnotes, plain figures, targets, links |
| `S3SyncService.*.cs` | settings, sync entry, versions, state, snapshots, cleanup, download, encryption |
| `UpdateService.cs`, `UpdatePackageDownloader.cs` | release metadata, proxy configuration, mirror probing, resumable range downloads, SHA-256 verification |
| `WpdKindleAccess.*.cs`, `WpdNativeEnumeration.cs` | devices, resources, annotations, books, shell items, and reusable native WPD batch enumeration/transfer session |
| `KindleDeviceService.*.cs` | detection, books, cache, transfer, resources, annotations, files, native |
| `HorizontalComposer.*.cs` | line breaking, Knuth-Plass, line placement, line justification and runs, images, tables |
| `GlyphShaper.cs` + `GlyphShaper.Variants.cs` | HarfBuzz shaping, system font loading, paired Latin/monospace and true Bold/Italic variants |
| `ReaderPage.*.cs` (Mobile) | navigation (request generations and exact chapter matching), position, input, one-to-one held-finger tracking with release-only enhanced time-based inertia and serialized page/chapter turns (`.Input.cs`, `.Paging.cs`, `MobileReaderScrollPhysics.cs`), iOS display-synchronized inertia and coalesced scroll chrome with exact pause/exit progress (`.Scroll.cs`), selection, footnote/figure detours and durable body progress, reading-time day accumulation/recovery (`.ReadingTime.cs`), chrome, lifecycle, native (actions, search), native presentation (revision-safe first drawn page) |
| `BookReflectionService.cs` + `BookReflectionFormatting.cs` | book-level reflection persistence, Markdown normalization, preview and citation helpers |
| `BookReflectionPage.axaml.cs` + `BookReflectionCitationSheet.axaml.cs` (Mobile) | mobile reflection editor, Markdown preview and annotation citation picker |
| `MobileShell.*.cs` | shell state, sheets, bars |
| `Libzora.Infrastructure/LegalDocuments.cs` | Offline legal text loaded from the bundled bilingual articles in `website/`. |
| `AppDataMigrationService.*.cs` | journal, journal I/O, payload, verification, types |
| `AppBackupService.*.cs` | export, snapshot/import, files |
| `TtsEnvironmentSetupService.*.cs` | edge-tts, install, python, process, types |
| `AiServices.cs` + `AiSettingsStore.cs` / `AiChatClient.cs` / `AiConversationModels.cs` | AI settings, conversation models and chat client |
| `MassStorageKindleDeviceService.*.cs` | detection, books, resources, annotations, device, files |
| `ComposerCore.cs` + `CellFactory*.cs` | layout core and cell factory |
| `ImageCropDetector.cs` + `EpubMangaDetector.cs` | bitmap border auto-crop and EPUB fixed/image manga detection |
| `MicroCss*.cs` | hints, borders, parsing, lengths |
| `VerticalComposer.*.cs` | text, glyphs, debug, cells, images |

## iOS native frontend

- `src/Libzora.Mobile.iOS/NativeUI/*.swift` — SwiftUI screens: bookshelf,
  library, reader (`NativeReader.swift`, `NativeReaderAssistant.swift`,
  `NativeBookReflection.swift`, `NativeBookReflectionPolicy.swift`, `NativeReflectionLiveEditor.swift`,
  `NativeMarkdownParser.swift`, `NativeMarkdown.swift`,
  `NativeBookOpenTransition.swift`, `NativeBookCloseTransition.swift` (window-level captured-reader close flight),
  `NativeBookOpenTransitionPolicy.swift`, `NativeSwipeDeletePolicy.swift`,
  `NativeLibraryBatchPolicy.swift`, `NativeLibraryBatchSelection.swift`,
  `NativeReaderHighlightPalette.swift`,
  `NativeReaderAdvancedTypography.swift`, `NativeReaderLatinFontPicker.swift`),
  settings, account, membership, theme, widgets.
- `NativeUI/NativeBridge.swift` — store, bridge requests/events, preferences and library refresh;
  `NativeBridge.Library.swift` — series front-cover and display ordering helpers;
  `NativeBridge.Reader.swift` — session-identified reader presentations (including same-book reopens), restore, queued opens and teardown;
  `NativeBridge.WidgetReader.swift` — widget reader intents and outgoing-first, latest-intent snapshot handoffs;
  `NativeReaderOpenPolicy.swift` — revision-safe latest-intent queue and active-open deduplication;
  `NativeBridge.Footnotes.swift` — session-scoped footnote event routing and isolated late-footer-refresh regression hooks.
- `NativeReaderEntryPresentation.swift`, `NativeReaderPresentationPolicy.swift` — first-drawn-frame and viewport acknowledgement gating, stable loading cover and cancellation.
- `NativeReaderFooterTapTarget.swift` — transparent native footer input without merging chapter/position accessibility labels or opening a book illustration.
- `NativeReaderOpenDiagnostics.swift` — opt-in Debug request/first-frame/error-frame/3D-flight timing without book identifiers or content (`--libzora-test-reader-open-metrics`); `tests/Libzora.Mobile.iOS.UITests/analyze-reader-open-timings.py` pairs stages with externally numbered real-book attempts.
- `NativePageSlideTransition.swift`, `NativeDisplayFrame.swift`, `NativeReaderSnapshot.swift` — native display commits and renderer-owned pixel snapshots for GPU-composited reader slides and cover closes; only library and reading-dashboard sessions use 3D book animations.
- `NativeBridge.Navigation.swift`, `NativeWidgetNavigationPolicy.swift` — latest-intent widget link routing, icon-first cold entry and tab handoffs that finish before backend teardown, without resetting live tab/navigation trees.
- `Libzora.Reader/Native{Pdf,}ReaderHost.Presentation.cs` — optional Core presentation-frame capability, notifying only after the current page was drawn.
- `EpubReaderPreparationService.Auxiliary.cs` — marks footnote/endnote-only
  spine documents so they stay resolvable but never count as a page, a chapter
  position, or a page-turn destination.
- `src/Libzora.Mobile.iOS/IOSNativeFrontend.*.cs` — C# side of the bridge,
  split by area (`Library`, `Reader`, `Settings`, `Fonts`, `Preferences`, `ReaderCacheWarmup`).
- `src/Libzora.Mobile.iOS/IOSMobileHost.cs` — host wiring.
- `src/Libzora.Mobile.iOS/IOSSecretProtector.cs`, `IOSSecretKeyMigration.cs` —
  device-only Keychain protection and verified migration of legacy sandbox keys.
- `src/Libzora.Mobile.iOS/NativeUI/NativePreferenceEdits.swift` — field-level
  optimistic preference writes, rollback baselines, widget-link and filter policies.
- `NativeUI/NativeLegalDocument.swift` — settings navigation to the bundled user agreement and privacy policy.
- `NativeUI/NativeStoragePage.swift` — storage usage chart, per-category breakdown and cache cleanup.
- `NativeLibraryChrome.swift`, `NativeLibraryScrollChromePolicy.swift`, `NativeShelfCards.swift`, `NativeBookSeriesShelf.swift` — bookshelf scroll chrome, interactive masthead/mask scroll policy, shared cards/navigation, and series panels split from the top-level library page.
- `NativeTrash.swift`, `NativeSwipeDeleteCard.swift`, `NativeDataSafetyPolicy.swift` — independent restore hit targets, acknowledged/confirmed deletion, and portable editing/onboarding policies.
- `NativeBookActions.swift`, `IOSNativeFrontend.BookFiles.cs`, `MobileBookFileExport.cs` — explicit reading statuses, exact/recent file selection, and byte-preserving temporary book exports.
- `NativeSyncSettings.swift`, `IOSNativeFrontend.Import.cs` — native sync form and serialized book/TXT imports, including optional rule previews.
- `NativeUI/NativeWelcomeView.swift`, `src/Libzora.Mobile/Views/WelcomeOverlay.axaml` — first-launch mobile welcome guide requiring explicit acceptance of the bundled User Agreement and Privacy Policy.
- `NativeUI/NativeAppleSignIn.swift` — native Sign in with Apple coordinator (SHA-256 nonce) and HIG button used by `NativeAccount.swift` for sign-in and Apple ID linking.
- `tests/Libzora.Mobile.iOS.UITests/NativeReadingStatsTests.swift` / `prepare-reading-stats-preview.py` — independent covered-book reading/listening palette captures and entry status-bar timing regressions.
- `tests/Libzora.Mobile.Tests/ReaderPageTransitionTests.ContinuousRegression.cs`, `tests/Libzora.Tests/ReaderContinuousProgressTests.cs`, `NativeReaderChapterContentCacheTests.cs` — scroll/seek percentage round trips, exact signed carry, reversal, committed-only saving, note-cache isolation, completion task ownership and cache bounds.
- `tests/Libzora.Mobile.iOS.UITests/ActualBookImportHarness/`, `prepare-actual-books-preview.py`, `ActualBookOpenTests` — isolated, real import/cover pipeline for all supplied EPUB/PDF/TXT/MOBI files, including safely repackaged expanded EPUBs; external source manifest and numbered two-pass open/scroll/restore captures.
- `tests/Libzora.Mobile.iOS.UITests/` and `.LogicTests/` — behaviour contracts; `WidgetHomeScreenTests` verifies real medium-widget book switches and, with `prepare-reader-scroll-preview.py`, finger-distance scrolling and bidirectional short-chapter handoffs; held-touch checkpoints plus `check-reader-held-drag.py` measure actual pixel displacement and release drift, with equal-distance velocity and multi-book open checks in the same suite; `NativeDataSafetyUITests` / `prepare-ios-safety-preview.py` use an independent covered-book/PDF/TXT fixture bundle for deletion, onboarding, editing and file-action regressions.

## Where to look for common tasks

| Task | Start here |
| --- | --- |
| Reader UI or page-turn behaviour | `MainWindow.ReaderPaging.cs`, `MainWindow.ReaderInteraction.cs` |
| EPUB parsing or pagination | `src/Libzora.Layout/IO/`, `src/Libzora.Layout/Layout/` |
| Manga mode (EPUB detection, crop, Webtoon) | `EpubMangaDetector.cs`, `ImageCropDetector.cs`, `src/Libzora.Reader/NativeReaderHost*.cs`, `src/Libzora.Mobile.iOS/NativeUI/NativeReader.swift` |
| PDF viewing, zoom, auto-crop | `src/Libzora.Reader/NativePdfReaderHost*.cs`, `PdfReaderLayout.cs` |
| Book library list, grid, selection | `MainWindow.Library*.cs` |
| Series stacking and volume promotion | `src/Libzora.Core/BookSeriesGrouping.cs`, `src/Libzora.App/SeriesShelfProjection.cs`, `MainWindow.LibrarySeries.cs` |
| Book import pipeline | `MainWindow.LibraryImport.cs`, `src/Libzora.Application/` |
| Kindle device transfer | `MainWindow.Stage3Device*.cs`, `src/Libzora.Infrastructure/` |
| S3 / WebDAV / iCloud sync | `S3SyncService*.cs`, `MainWindow.Stage3SettingsS3*.cs`, `docs/icloud-sync.md` |
| Backup and encryption | `MainWindow.Stage3Backup.cs`, `src/Libzora.Infrastructure/` |
| SQLite schema or queries | `src/Libzora.Infrastructure/SqliteBookLibraryService*.cs` |
| iOS screen | `src/Libzora.Mobile.iOS/NativeUI/`, `IOSNativeFrontend.*.cs` |
| Widgets | `src/Libzora.Widgets/Shared/WidgetViews.swift` (continue/stats/empty states), `WidgetTheme.swift` (shared heading/fonts/metrics), `WidgetContinueBooksLayout.swift` (adaptive book slots), `WidgetReadingTreeView.swift` (tree widget layout), `WidgetReadingTreeModel.swift` (growth/activity profile), `WidgetReadingTreeGeometry.swift` (deterministic skeleton/viewport, root-anchored 82% tree scale, independent sky band and bounded single-tier fringe; never deform the crown around the sun or cascade outer twigs toward the ground), `WidgetReadingTreeBotanicalGeometry.swift` (scale-locked accent metrics and translation-invariant petals), `WidgetReadingTreeSolarTerms.swift` (Foundation-only astronomical term calendar and local civil-day boundaries), `WidgetReadingTreePhenology.swift` (24 distinct, growth-independent foliage/bud/frost/snow profiles), `WidgetReadingTreeCanvas.swift` / `WidgetReadingTreePrimitives.swift` / `WidgetReadingTreePalette.swift` / `WidgetReadingTreeDecorations.swift` / `WidgetReadingTreeSolarTermDecorations.swift` (branch-anchored buds/bloom clusters/dew and frost), `WidgetReadingTreeSolarTermScene.swift` / `WidgetReadingTreeSolarTermMotifs.swift` (bounded atmospheric support, no detached oversized leaf/flower/twig badges; progressive autumn gold) / `WidgetReadingTreeFestivalLayout.swift` (pure hero-motif identities and scale-locked bounds), `WidgetReadingTreeFestivalDetails.swift` / `WidgetReadingTreeFestivalMotifs.swift` (canonical holiday compositions and vector primitives shared by all growth stages; overlapping holidays retain both motifs), `NativeWidgets.swift` |
| Plugin API | `docs/plugins.md`, `src/Libzora.Core/` plugin contracts |
| MCP 接入、权限与桌面托管 | `docs/mcp.md`, `src/Libzora.McpServer/`, `MainWindow.McpRuntime.cs` |

## Build and test

- Widget reading-tree regressions: `tests/Libzora.Mobile.iOS.LogicTests/WidgetReadingTreeLogicTests.swift` covers growth, scale-locked botanical geometry, crown/sky separation, seasonal retention, recognizable festival hero silhouettes/bounds and simultaneous holidays; `WidgetSolarTermLogicTests.swift` covers all 24 astronomical term dates, local civil-day/time-zone boundaries, leap years and rollover. Both are registered in `run-tests.sh`; native Swift/WidgetKit builds still require macOS/Xcode.
- Kindle USB sync regressions: `tests/Libzora.App.Tests/KindleAnnotationProgressTests.cs`, `KindleBookmarkFullSyncTests.cs`, `KindleFullSyncCompletionTests.cs`, `KindleLibraryLayoutTests.cs`, and `tests/Libzora.Tests/KindleAnnotationTextCacheTests.cs` cover task ownership, modal safety, partial outcomes, post-import skipped annotations and exact-edition text reuse.
- `tests/Libzora.App.Tests/KindleSettingsExitTests.cs` verifies that changing Kindle delivery settings does not create an unrelated cloud-sync draft or block quitting when no sync key is configured.

```bash
# Desktop (macOS example)
dotnet build src/Libzora.Desktop.MacOS/Libzora.Desktop.MacOS.csproj

# Fast UI-layer check while iterating
dotnet build src/Libzora.App/Libzora.App.csproj

# Core suites
dotnet test tests/Libzora.Tests/Libzora.Tests.csproj
dotnet test tests/Libzora.App.Tests/Libzora.App.Tests.csproj
```

- MCP 服务端测试：先构建 `src/Libzora.McpServer`，再把产物 DLL 路径设为 `LIBZORA_MCP_TEST_SERVER`。
  `python -m unittest discover -s tests/Libzora.McpServer.Tests -p test_mcp_protocol.py -v` 覆盖 stdio/HTTP 协议、鉴权与动态权限；
  `python tests/Libzora.McpServer.Tests/test_mcp_queries.py` 和 `test_content_tools.py` 覆盖查询、设备选源、正文与回收站分页。
- iOS is built with `scripts/` helpers or Xcode; see
  [ios-development.md](ios-development.md) and [ios-native-frontend.md](ios-native-frontend.md).
- General AI/maintainer rules are in `AGENTS.md`.

## Code organisation rules

1. Keep a source file under ~800 lines. When a `MainWindow` partial or service
   grows past that, split it along an existing feature boundary rather than
   adding a new `#region`.
2. Name new partials `MainWindow.<Area><Aspect>.cs` so the file list stays
   sortable by feature.
3. Put business orchestration in `Libzora.Application`, not in the window.
   The window should translate UI intent into service calls.
4. Put platform-specific behaviour behind a `Libzora.Core` interface and
   implement it in `Libzora.Platform.*`.
5. Every behavioural change needs a test in `tests/`; UI-layer changes should
   also be run in the simulator or desktop app.

## 关键约束

- 阅读进度使用 `ReaderContentPosition` 保存正文偏移、图片序号、备用页索引和页内位置；不得只依赖 `ScrollPosition` 数值跨模式恢复。
- 耗时操作继续使用后台任务中心展示进度和完成记录，避免在主窗口重新分散临时进度面板。
- EPUB 落盘必须继续净化 `script`、`iframe`、`on*`、`javascript:` 和外部资源；不要启用书籍脚本或扩大导航白名单。
- Kreader 切章和导航沿用取消令牌、会话序号和 gate；禁止从宿主回调直接并发切章。加载中、已取消和旧请求不得回写当前阅读位置。
- 正文偏移必须遵循 `XhtmlChapterLoader` 的 `textContent` 约定，否则旧批注、搜索、书签和进度会错位。
- 竖排分页是固定字格布局；`VerticalWriting` 与双页、滚动模式的组合规则不能随意放宽。数字、拉丁字符、禁则和标点规则集中在 `src/Libzora.Layout`。
- SQLite 新表和索引使用 `IF NOT EXISTS`；旧表加列前检查 `PRAGMA table_info`。新增同步实体必须在 `S3SyncService.EntityRegistry.cs` 注册，并补齐增量、合并、删除、清理和对象引用测试。
- 同步协议新增可选字段时保持当前版本 6，并保留未知字段及原始时间戳；字段改名、删除、类型变化或语义变化必须提高最低读取协议。存在未知数据时不得自动淘汰远端快照或清理对象。
- Windows WebView2 指针由 Avalonia 管理，不得手动释放或反射操作 COM 类型。
- AXAML 初始化期间可能触发 UI 事件，保留空值和就绪状态守卫。
- UI 保持现有黑白灰、直角细线和低干扰视觉风格。新增可操作控件应补充 `AutomationProperties.Name`。
- 随包插件：`plugins/book-translation` 由 `src/Libzora.App/Libzora.App.csproj` 复制到输出目录的 `bundled-plugins/`，桌面端启动时由 `PluginManager.InstallBundled` 装进数据根目录的 `plugins/`。不要直接放进程序目录的 `plugins/`，因为 macOS/Linux 的数据根目录不在程序目录。修改插件源码后必须递增它的 `manifest.json` 版本号，否则已安装的用户收不到更新。用户卸载过的随包插件不会被自动装回，这个行为依赖 `bundled-plugins.json`，不要删掉。新增随包插件时，在 csproj 中照同样方式加一组 `Content`。UI 测试窗口（`SettingsTests.TestWindow.Create`）把 `_bundledPluginsDirectory` 设为 null，否则随包插件会被自动装进测试数据目录，干扰插件相关断言。
- 插件接口（`apiVersion` 1）只做增量：新增方法要同时加进 `PluginBridge.Methods`（`libzora.capabilities.methods` / `libzora.has()` 依赖它）、`PluginPageComposer` 的桥接模板、`sdk/libzora.d.ts` 和 `sdk/libzora-mock.js`，并更新 `docs/plugins.md`。不要删改已有方法的参数和返回字段；不兼容改动只能放到 apiVersion 2。新增权限要在 `MainWindow.Plugins.cs` 的权限说明、`libzora-plugin validate` 的输出和 `BuildCapabilities` 中同步。
- 插件签名：官方私钥在维护者机器的 `~/.config/libzora/plugin-signing/official-p256.pem`（密钥 ID `f0ea42f21080a2fb`），公钥写在 `PluginSignature.OfficialKeys`。私钥绝不能进仓库；丢失后只能换新钥并发版更新 `OfficialKeys`，已装用户升级时会看到“签名者变了”的警告。CI 若要发布插件，把私钥存为 secret，写到临时文件后用环境变量 `LIBZORA_PLUGIN_SIGNING_KEY` 指向它。
- 插件安装和升级只通过本地 `.libzoraplugin` 导入，开发模式支持从文件夹安装；不提供在线插件目录和插件在线更新检查。`scripts/publish-plugins.sh` 仍用官方私钥把 `plugins/` 打包签名到 `website/plugins/`，用于手动下载后本地导入，不生成在线索引。保留插件运行时、权限和签名校验、随包插件及其升级行为。
- 插件脚本（词典/翻译/后台）在 `PluginScriptRuntime` 的 Jint 沙箱里运行，每次调用新建引擎，经同一个 `PluginBridge` 做权限检查；不要给它开放 CLR 访问或任何需要弹窗的宿主接口。后台调度在 `PluginBackgroundScheduler`，状态文件 `plugin-data/background-state.json`。
- `Strings.zh-CN.axaml` / `Strings.en-US.axaml` 不能有重复键（曾在 820df2e 引入过 `Ui.Auto.39932F24FE11A6BA` 重复，已删除）；新增文案前先搜索键是否已存在。
- 内置字体兼容层依赖 Avalonia 12.1.1 私有字体 API。升级 Avalonia 或更换内置字体时必须重跑字体生命周期、样式组合和完整 UI 回归。

## 跨平台验证与交付

先根据改动、依赖关系和用户指定目标确定受影响的平台；开发机器的系统不等同于产品目标。默认在当前开发平台构建与任务相关的项目并运行适当测试；用户明确指定其他目标时，按指定目标验证。不默认构建所有平台，也不因在 Windows 开发 iOS 专属代码就交付 Windows 桌面包。无法验证指定目标时，先完成能运行的检查，说明缺少的环境与剩余验证，不把其他平台的结果当成该目标通过。纯文档修改无需构建应用，除非用户明确要求。

| 改动范围 | 应检查的影响及优先验证 |
| --- | --- |
| `Core`、`Application`、`Infrastructure`、`Layout`、`Reader` | 检查桌面和移动端调用方；按改动运行 `tests/Libzora.Tests`、`tests/Libzora.App.Tests`、`tests/Libzora.Platform.Common.Tests` 和相关移动端测试。需要关注平台实现、字体、原生库或路径时，列出受影响但未验证的平台。 |
| `App` 或桌面 head / `Platform.*` | 检查相关桌面平台；运行相关核心或 UI 测试。Windows WPD 等修改还应在 Windows 运行 `tests/Libzora.Tests.Windows`；macOS MTP、Linux 平台能力需在对应环境验证。 |
| `Mobile` 共享代码 | 考虑 Android、iOS 及桌面预览；运行相关 `tests/Libzora.Mobile.Tests` 和 `tests/Libzora.Mobile.Coordinator.Tests`，以及受影响的核心测试。共享测试通过不代表移动端应用或设备验证通过。 |
| Android / iOS 专属代码、原生桥接或资源 | 构建并测试相关目标；检查共享层和另一端是否受到接口或数据格式变化影响。用对应模拟器或真机验证受影响行为，环境不可用时记录未覆盖项。 |
| 同步、备份、持久化或格式兼容 | 检查各客户端、旧数据和升级路径；除相关自动测试外，按改动评估跨平台互操作及真实服务或设备验证。 |

示例测试入口（按改动选择；默认排除 `Slow`，需要慢测试时增加 `-p:RunSlowTests=true`）：

```bash
dotnet test tests/Libzora.Tests/Libzora.Tests.csproj
dotnet test tests/Libzora.App.Tests/Libzora.App.Tests.csproj
dotnet test tests/Libzora.Platform.Common.Tests/Libzora.Platform.Common.Tests.csproj
dotnet test tests/Libzora.Mobile.Tests/Libzora.Mobile.Tests.csproj
dotnet test tests/Libzora.Mobile.Coordinator.Tests/Libzora.Mobile.Coordinator.Tests.csproj
# Windows only, for relevant WPD / platform changes
dotnet test tests/Libzora.Tests.Windows/Libzora.Tests.Windows.csproj
```

桌面项目的构建入口见 [AGENTS.md](../AGENTS.md#5-build-test--known-gotchas)。移动端与桌面分属不同解决方案，`Libzora.sln` 的结果不能代表移动端通过。Android 项目 `src/Libzora.Mobile.Android/Libzora.Mobile.Android.csproj` 需要相应 .NET Android workload 和 Android SDK；按目标设备选择模拟器或真机及架构。iOS 项目 `src/Libzora.Mobile.iOS/Libzora.Mobile.iOS.csproj` 的构建和 Swift 逻辑测试需要 macOS、Xcode 和相应 .NET iOS workload；模拟器与真机的 RID、签名和安装要求不同，见 [iOS 开发指南](ios-development.md) 与 [iOS 原生前端](ios-native-frontend.md)。`dotnet workload list` 可查看已安装 workload；具体版本和设备状态需在验证时核对。

提交结果时分别报告实际运行的**构建、自动测试、应用启动或模拟器、真机 / 外设**，包括平台、架构、命令与结果；注明未执行的项目和原因。编译或共享测试通过不等于应用启动、UI 交互、真实设备或跨平台互操作已验证。

### 更新下载与镜像

更新检查、校验文件和安装包使用同一套代理设置；软件代理为空时遵循系统代理，填写 HTTP/HTTPS 代理时使用该地址。更新清单中安装包和 `SHA256SUMS.txt` 各自可选添加 `mirror_urls` HTTPS 地址数组，例如 `"mirror_urls": ["https://<cn-host>/path/package", "https://<global-host>/path/package"]`。这些地址必须由服务端实际部署、与主地址提供同一版本及同一内容，清单中的主地址仍为 `browser_download_url`。客户端探测安装包主地址和最多四个镜像，通过当前网络/代理选择响应最快的可用地址，失败时尝试其他已探测地址；校验文件按地址顺序回退。这反映实际网络路径，不依赖账号区域或 IP 地理定位。没有配置其他镜像时继续使用现有主地址。

服务器正确支持 HTTP Range 时，大包按四段并发并保留按 SHA-256 和长度区分的未完成片段，重试可续传；服务器不支持或不再遵守 Range 时回退完整下载。只有完整文件通过 `SHA256SUMS.txt` 校验后才可交给安装器。新增镜像并不会自动部署国内或国外服务器，也不会改变账号数据的区域隔离规则。

当前 [PR 自动验证](../.github/workflows/cross-platform.yml) 在 Linux x64 执行便携测试、UI 冒烟和 Linux 打包检查；它不会自动证明 Windows、macOS、Android 或 iOS 通过。[开发构建](../.github/workflows/dev-build.yml) 是手动触发的多平台流程，并可能产生发布产物，不能当作每个 PR 已自动执行，也不要仅为验证而擅自触发发布。检查实际 CI 结果并记录覆盖范围。

### Windows 桌面 Debug 交付

当 Windows 桌面应用属于本次目标时，按既有约定生成自包含 Windows x64 Debug 版；仅 Windows 是开发主机并不自动使其成为交付目标：

```powershell
dotnet publish src\Libzora.Desktop.Windows\Libzora.Desktop.Windows.csproj -c Debug -p:Platform=x64 -r win-x64 --self-contained true -p:PublishSingleFile=false
robocopy src\Libzora.Desktop.Windows\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\publish artifacts\Libzora-debug-win-x64-latest /E /XF libzora-crash.log /XD data backups
```

`robocopy` 退出码不大于 7 表示成功。同步只覆盖文件，不能删除 `data/`、`backups/` 或其他用户运行数据；交付前确认 `Libzora.exe`、`hostfxr.dll`、`hostpolicy.dll`、`coreclr.dll` 存在，必要且环境允许时从 `artifacts/Libzora-debug-win-x64-latest/Libzora.exe` 启动冒烟测试。覆盖同步可能留下旧程序文件；需要验证干净产物时，使用未使用过的独立目录作为 `dotnet publish -o` 输出并在该目录检查，明确说明固定交付目录可能有残留，勿删除现有目录或数据。除非用户明确要求，不生成 Release EXE、安装包或便携包。

### 历史验证记录

2026-10-22、提交 `db7837f` 的交接曾记录 `System.Security.Cryptography.Pkcs 10.0.0` 的依赖审计失败；当前项目已显式引用更新版本，是否通过仍须以当前审计为准。2026-10-17 的快速回归结果也不能作为后续提交的测试结论。旧交接的完整内容可通过 Git 历史查看。
