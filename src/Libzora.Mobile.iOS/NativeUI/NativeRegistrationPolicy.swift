import Foundation

struct NativeRegistrationPending: Decodable {
    let registrationId: String
    let expiresAt: String

    var expiry: Date? {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = formatter.date(from: expiresAt) { return date }
        formatter.formatOptions = [.withInternetDateTime]
        return formatter.date(from: expiresAt)
    }
}

/// Anonymous UI state only. Applying pending or resend never supplies a login.
struct NativeRegistrationPolicy {
    private(set) var pending: NativeRegistrationPending?
    private(set) var resendAt = Date.distantPast

    mutating func update(_ pending: NativeRegistrationPending, now: Date) {
        self.pending = pending
        resendAt = now.addingTimeInterval(60)
    }
    mutating func clear() { pending = nil; resendAt = .distantPast }
    func remainingSeconds(_ now: Date) -> Int {
        guard let expiry = pending?.expiry else { return 0 }
        return max(0, Int(ceil(expiry.timeIntervalSince(now))))
    }
    func resendSeconds(_ now: Date) -> Int { max(0, Int(ceil(resendAt.timeIntervalSince(now)))) }
    func canResend(_ now: Date) -> Bool { remainingSeconds(now) > 0 && resendSeconds(now) == 0 }
    func canConfirm(_ code: String, now: Date) -> Bool {
        remainingSeconds(now) > 0 && code.utf8.count == 8 && code.utf8.allSatisfy { $0 >= 48 && $0 <= 57 }
    }
}
