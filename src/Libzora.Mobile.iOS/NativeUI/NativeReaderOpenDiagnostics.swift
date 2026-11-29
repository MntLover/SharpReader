import Foundation
import QuartzCore
import SwiftUI

/// Opt-in Debug timing; no book identifiers, titles, paths or content are logged.
@MainActor
internal enum NativeReaderOpenDiagnostics {
#if DEBUG
    private static var session: String?
    private static var started: CFTimeInterval = 0
    private static var stages: Set<String> = []

    static func begin(sessionId: String) {
        guard ProcessInfo.processInfo.arguments.contains("--libzora-test-reader-open-metrics") else { return }
        session = sessionId
        started = CACurrentMediaTime()
        stages = []
        mark("request", sessionId: sessionId)
    }

    static func mark(_ stage: String, sessionId: String) {
        guard session == sessionId, stages.insert(stage).inserted else { return }
        NSLog("LIBZORA_READER_OPEN_METRIC stage=%@ elapsed_ms=%.1f", stage, (CACurrentMediaTime() - started) * 1000)
    }
#else
    static func begin(sessionId: String) {}
    static func mark(_ stage: String, sessionId: String) {}
#endif
}

/// Exact progress only for explicitly opted-in touch regression captures.
internal struct NativeReaderTestProgressValue: ViewModifier {
    let progress: Double
    @ViewBuilder func body(content: Content) -> some View {
#if DEBUG
        if ProcessInfo.processInfo.arguments.contains("--libzora-test-reader-scroll-metrics") {
            content.accessibilityValue(String(format: "%.10f", progress))
        } else {
            content
        }
#else
        content
#endif
    }
}
