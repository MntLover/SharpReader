import SwiftUI
import UIKit

@MainActor
extension NativeStore {
    /// A widget can deep-link into a book before the shelf has loaded, or
    /// while another book is open. Keep the request until a fresh library
    /// snapshot can resolve it and the reader is free.
    func openRequestedBook(_ bookId: String, source: NativeBookOpenSource) {
        let duplicate = NativeReaderOpenPolicy.isDuplicate(
            bookId: bookId, openingBookId: openingReaderBookId, openingGeneration: openingReaderGeneration,
            currentGeneration: readerOpenGeneration, readerBookId: readerBook?.id,
            closing: closingReader, hasPending: pendingOpenBookId != nil || queuedReaderOpen.pending != nil
        )
        // Repeated taps on the same active book should not cut its current
        // entry flight, but a pending tab intent still has to be superseded.
        if duplicate, widgetNavigationIntent.destination == .book(bookId),
           requestedTab == nil, (widgetTabTask == nil || awaitingWidgetBookForeground) { return }
        let revision = beginWidgetNavigation(.book(bookId))
        pendingReaderRestore = nil
        if duplicate {
            widgetNavigationIntent.markPresented(revision)
            return
        }
        let useBrandCover = NativeWidgetNavigationPolicy.shouldUseLaunchBrandCover(
            preparingLibrary: preparingLibrary, libraryLoaded: libraryLoaded, restoringReader: restoringReader
        )
        if canOpenReader && useBrandCover {
            beginLaunchBrandCover(resetTimer: false)
            pendingWidgetReaderSnapshot = nil
            restoringReader = true
        } else if !useBrandCover {
            dismissLaunchBrandCover()
            pendingWidgetReaderSnapshot = nil
            dismissWidgetEntrySnapshotCover()
        }
        readerEntrySnapshot = pendingWidgetReaderSnapshot
        queuedReaderOpen.clear()
        pendingOpenBookId = bookId
        pendingOpenSource = source
        pendingBookRequiredRevision = libraryRefreshRevision > appliedLibraryRevision
            ? libraryRefreshRevision : libraryRefreshRevision + 1
        if preparingLibrary || (source == .widget && !libraryLoaded) {
            restoringReader = true
        } else if openingReader {
            readerOpenGeneration += 1
        } else if libraryLoaded {
            if NativeWidgetNavigationPolicy.shouldAwaitForegroundBeforeBookOpen(
                isWidgetSource: source == .widget,
                useBrandCover: useBrandCover,
                isApplicationActive: UIApplication.shared.applicationState == .active
            ) {
                awaitingWidgetBookForeground = true
                widgetTabTask = Task { @MainActor [weak self] in
                    guard let self else { return }
                    defer {
                        if self.widgetNavigationIntent.isCurrent(revision) {
                            self.widgetTabTask = nil
                            self.awaitingWidgetBookForeground = false
                        }
                    }
                    await self.waitForWidgetForegroundCommit()
                    guard !Task.isCancelled, self.widgetNavigationIntent.isCurrent(revision) else { return }
                    self.awaitingWidgetBookForeground = false
                    self.openPendingReaderIfNeeded()
                }
            } else {
                openPendingReaderIfNeeded()
            }
        } else {
            perform { try await self.refreshLibrary() }
        }
    }

    func readerPresentationAppeared(for sessionId: String) {
        if readerPresentation?.id == sessionId { readerPresentationActive = true }
    }

    func readerPresentationDismissed() {
        readerPresentationActive = false
        openPendingReaderIfNeeded()
        openQueuedReaderIfNeeded()
    }

    /// Tabs wait for modal dismissal, not the backend save/dispose work.
    func dismissReaderForTab() {
        queuedReaderOpen.clear()
        readerOpenGeneration += 1
        restoringReader = false
        if openingReader {
            openingBookReadyId = nil
            openingBookTransition = nil
            dismissReaderPresentation()
        } else if readerBook != nil {
            perform { await self.closeReader(animated: false, preserveWidgetCover: true) }
        }
    }

    func openPendingReaderIfNeeded() {
        guard canOpenReader else { restoringReader = false; return }
        guard let bookId = pendingOpenBookId, libraryLoaded, !preparingLibrary,
              !awaitingWidgetBookForeground, txtReview == nil, !txtPresentationActive,
              !openingReader, !closingReader, !restartRequired else { return }
        if readerBook == nil && pendingOpenSource == .widget && !launchBrandActive
            && widgetEntrySnapshotCover == nil {
            beginWidgetEntrySnapshotCover()
        }
        if readerBook != nil {
            perform {
                guard self.pendingOpenBookId != nil else { return }
                await self.closeReader(animated: false, preservePendingOpen: true)
            }
            return
        }
        guard !readerPresentationActive else { return }
        let book = library.first(where: { $0.id == bookId })
        switch NativeBookLinkResolution.decide(found: book != nil, snapshotRevision: appliedLibraryRevision,
                                              requiredRevision: pendingBookRequiredRevision) {
        case .refresh:
            guard pendingBookRefreshTask == nil else { return }
            pendingBookRefreshTask = Task {
                var refreshed = false
                do { try await refreshLibrary(); refreshed = true }
                catch {
                    if pendingOpenBookId == bookId {
                        readerEntrySnapshot = nil
                        pendingWidgetReaderSnapshot = nil
                        pendingOpenBookId = nil
                        dismissLaunchBrandCover()
                        dismissWidgetEntrySnapshotCover()
                        restoringReader = false
                        if !Task.isCancelled { failure = error.localizedDescription }
                    }
                }
                pendingBookRefreshTask = nil
                if refreshed || pendingOpenBookId != nil && pendingOpenBookId != bookId { openPendingReaderIfNeeded() }
            }
        case .missing:
            readerEntrySnapshot = nil
            pendingWidgetReaderSnapshot = nil
            pendingOpenBookId = nil
            dismissLaunchBrandCover()
            dismissWidgetEntrySnapshotCover()
            restoringReader = false
            showToast(L("书籍已不存在。"))
        case .open:
            guard let book else { return }
            let revision = queuedReaderOpen.revision
            perform {
                guard self.queuedReaderOpen.revision == revision,
                      self.pendingOpenBookId == bookId, self.readerBook == nil,
                      !self.readerPresentationActive, !self.openingReader, !self.closingReader else { return }
                let source = self.pendingOpenSource
                self.pendingOpenBookId = nil
                try await self.openReader(book, source: source)
            }
        }
    }
}
