import Foundation

@main
struct NativeReaderPresentationLogicTests {
    static func main() {
        var assertions = 0
        func check(_ condition: Bool, _ message: String) {
            assertions += 1
            if !condition { fatalError(message) }
        }
        var entry = NativeReaderPresentationPolicy()
        check(!entry.begin(ready: false, frameReady: false, frameRevision: 0,
            acknowledgedRevision: nil, hasError: false, sessionIsCurrent: true), "A mounted reader is not a rendered page")
        check(!entry.begin(ready: true, frameReady: false, frameRevision: 1,
            acknowledgedRevision: 1, hasError: false, sessionIsCurrent: true), "Ready alone must not expose blank paper")
        check(!entry.begin(ready: true, frameReady: true, frameRevision: 1,
            acknowledgedRevision: 2, hasError: false, sessionIsCurrent: true), "Old viewport frames cannot reveal a new layout")
        check(!entry.begin(ready: true, frameReady: true, frameRevision: 2,
            acknowledgedRevision: 2, hasError: false, sessionIsCurrent: false), "Canceled sessions cannot reveal")
        check(entry.begin(ready: true, frameReady: true, frameRevision: 2,
            acknowledgedRevision: 2, hasError: false, sessionIsCurrent: true), "A drawn and acknowledged current viewport can reveal")
        check(!entry.begin(ready: true, frameReady: true, frameRevision: 3,
            acknowledgedRevision: 3, hasError: false, sessionIsCurrent: true), "A later reflow cannot replay the entry animation")
        var failed = NativeReaderPresentationPolicy()
        check(failed.begin(ready: false, frameReady: false, frameRevision: 0,
            acknowledgedRevision: nil, hasError: true, sessionIsCurrent: true), "Errors must release the entry cover without waiting for rendering")
        var zero = NativeReaderPresentationPolicy()
        check(!zero.begin(ready: true, frameReady: true, frameRevision: 0,
            acknowledgedRevision: 0, hasError: false, sessionIsCurrent: true), "An unarmed frame is not valid")
        check(NativeWidgetNavigationPolicy.shouldAnimateTab(currentTab: 0, targetTab: 2,
            readerVisible: false, libraryReady: true, reduceMotion: false, powerSaving: false), "Reading tree/stat widgets slide to dashboard")
        check(!NativeWidgetNavigationPolicy.shouldAnimateTab(currentTab: 2, targetTab: 2,
            readerVisible: false, libraryReady: true, reduceMotion: false, powerSaving: false), "Same-page widget navigation must not replay")
        check(NativeWidgetNavigationPolicy.shouldAnimateTab(currentTab: 2, targetTab: 2,
            readerVisible: true, libraryReady: true, reduceMotion: false, powerSaving: false), "A reader covering the dashboard still needs a page handoff")
        check(!NativeWidgetNavigationPolicy.shouldAnimateTab(currentTab: 0, targetTab: 2,
            readerVisible: false, libraryReady: true, reduceMotion: true, powerSaving: false), "Tab navigation respects Reduce Motion")
        check(!NativeWidgetNavigationPolicy.shouldAnimateTab(currentTab: 0, targetTab: 2,
            readerVisible: false, libraryReady: false, reduceMotion: false, powerSaving: false), "A cold launch must not flash a shelf to animate it out")
        check(NativeReaderPresentationPolicy.widgetTransitionDuration > 0
            && NativeReaderPresentationPolicy.widgetTransitionDuration <= 0.35,
            "Widget navigation stays snappy")
        check(NativeBookOpenTransitionPolicy.pageTransitionDuration > 0
            && NativeBookOpenTransitionPolicy.pageTransitionDuration <= 0.35,
            "Ordinary iOS page slides stay snappy")
        check(NativeWidgetNavigationPolicy.shouldUseLaunchBrandCover(
            preparingLibrary: true, libraryLoaded: false, restoringReader: false),
            "Cold widget launch enters through the icon brand cover")
        check(NativeWidgetNavigationPolicy.shouldUseLaunchBrandCover(
            preparingLibrary: false, libraryLoaded: false, restoringReader: false),
            "Unloaded shelf widget launch still uses the icon brand cover")
        check(NativeWidgetNavigationPolicy.shouldUseLaunchBrandCover(
            preparingLibrary: false, libraryLoaded: true, restoringReader: true),
            "Interrupted launch restore still uses the icon brand cover")
        check(!NativeWidgetNavigationPolicy.shouldUseLaunchBrandCover(
            preparingLibrary: false, libraryLoaded: true, restoringReader: false),
            "Warm widget tap slides directly from the current page without the icon cover")
        check(NativeWidgetNavigationPolicy.shouldAwaitForegroundBeforeBookOpen(
            isWidgetSource: true, useBrandCover: false, isApplicationActive: false),
            "Warm widget book links from background wait for foreground commit before snapshotting")
        check(!NativeWidgetNavigationPolicy.shouldAwaitForegroundBeforeBookOpen(
            isWidgetSource: true, useBrandCover: false, isApplicationActive: true),
            "Active foreground widget book links snapshot immediately without extra wait")
        check(!NativeWidgetNavigationPolicy.shouldAwaitForegroundBeforeBookOpen(
            isWidgetSource: true, useBrandCover: true, isApplicationActive: false),
            "Cold widget launches use the brand cover instead of waiting for a live background snapshot")
        check(!NativeWidgetNavigationPolicy.shouldAwaitForegroundBeforeBookOpen(
            isWidgetSource: false, useBrandCover: false, isApplicationActive: false),
            "Non-widget book opens do not wait for widget foreground commits")
        var navigation = NativeWidgetNavigationIntent()
        let dashboardRequest = navigation.begin(.tab(2))
        check(navigation.isCurrent(dashboardRequest) && navigation.isTabPresentationPending,
              "A new dashboard intent is pending until its actual slide completes")
        let samePageRequest = navigation.begin(.tab(0))
        check(!navigation.isCurrent(dashboardRequest) && navigation.destination == .tab(0),
              "A same-page link cancels the previous different destination rather than being ignored")
        check(!navigation.markPresented(dashboardRequest) && navigation.isTabPresentationPending,
              "A stale completion cannot release a newer page's presentation barrier")
        check(navigation.markPresented(samePageRequest) && !navigation.isTabPresentationPending,
              "An already visible page releases its barrier without replaying an animation")
        let bookRequest = navigation.begin(.book("b1"))
        check(!navigation.isCurrent(samePageRequest) && !navigation.isTabPresentationPending,
              "A book link supersedes tabs without waiting for a tab-only handoff")
        let latest = navigation.begin(.tab(1))
        check(!navigation.markPresented(bookRequest) && navigation.isCurrent(latest),
              "The latest materials link wins over an older book callback")
        check(NativeWidgetNavigationPolicy.canPresentTab(libraryPreparing: false, readerVisible: false),
              "A dismissed reader can reveal a tab while its backend is still opening or closing")
        check(!NativeWidgetNavigationPolicy.canPresentTab(libraryPreparing: true, readerVisible: false)
                && !NativeWidgetNavigationPolicy.canPresentTab(libraryPreparing: false, readerVisible: true),
              "Neither an unprepared shell nor a live modal can be exposed prematurely")
        for opening in [false, true] {
            for transition in [false, true] {
                for presented in [false, true] {
                    for pendingWidgetBook in [false, true] {
                        check(NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
                            openingReader: opening, hasOpenTransition: transition,
                            readerPresented: presented, hasPendingWidgetBook: pendingWidgetBook
                        ) == (opening || transition || presented || pendingWidgetBook),
                        "Shell status bar stays hidden across widget reader dismissal and replacement, but returns after cancellation or normal close")
                    }
                }
            }
        }
        check(NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: false, hasOpenTransition: false,
            readerPresented: false, hasPendingWidgetBook: true),
            "The widget replacement gap must not expose the battery/status bar")
        check(!NativeBookOpenTransitionPolicy.shouldHideReaderStatusBar(
            chromeVisible: true, hasOpenTransition: false),
            "Visible reader chrome still owns and can reveal its status bar above the hidden shell")
        check(!NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: false, hasOpenTransition: false,
            readerPresented: true, closingReader: false, readerChromeVisible: true,
            hasPendingWidgetBook: false),
            "Shell pre-aligns its status bar when reader chrome is visible so closing does not blink the battery bar")
        check(!NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: false, hasOpenTransition: false,
            readerPresented: true, closingReader: true, readerChromeVisible: false,
            hasPendingWidgetBook: false),
            "Normal reader dismissal keeps the shell status bar visible while awaiting fullScreenCover onDismiss")
        check(NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: false, hasOpenTransition: false,
            readerPresented: true, closingReader: true, readerChromeVisible: true,
            hasPendingWidgetBook: true),
            "Widget book replacement still hides the shell status bar even while closing from visible reader chrome")
        check(NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: true, hasOpenTransition: false,
            readerPresented: false, closingReader: false, readerChromeVisible: true,
            hasPendingWidgetBook: false),
            "Opening a book normally hides the shell status bar regardless of stale chrome state")
        check(!NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: true, hasOpenTransition: false,
            readerPresented: false, hasPendingWidgetBook: false, keepsStatusBarDuringCoverOpen: true),
            "Keep the iPad shelf safe area stable before the cover flight mounts")
        check(!NativeBookOpenTransitionPolicy.shouldHideShellStatusBar(
            openingReader: false, hasOpenTransition: true,
            readerPresented: true, hasPendingWidgetBook: false, keepsStatusBarDuringCoverOpen: true),
            "Keep the iPad shelf safe area stable until the flight lands")
        check(!NativeBookOpenTransitionPolicy.shouldHideReaderStatusBar(
            chromeVisible: false, hasOpenTransition: true, keepsStatusBarDuringCoverOpen: true),
            "The presented iPad reader preserves the status bar during the flight")
        check(NativeBookOpenTransitionPolicy.shouldHideReaderStatusBar(
            chromeVisible: false, hasOpenTransition: false, keepsStatusBarDuringCoverOpen: true),
            "The iPad status bar hides once the cover flight finishes")
        print("Passed \(assertions) reader presentation and widget navigation assertions.")
    }
}
