import Foundation

@main
struct NativeRegistrationLogicTests {
    static func main() throws {
        let now = Date(timeIntervalSince1970: 1_800_000_000)
        let formatter = ISO8601DateFormatter()
        let pending = NativeRegistrationPending(registrationId: UUID().uuidString,
            expiresAt: formatter.string(from: now.addingTimeInterval(900)))
        var policy = NativeRegistrationPolicy()
        precondition(!policy.canConfirm("12345678", now: now))
        policy.update(pending, now: now)
        precondition(policy.pending?.registrationId == pending.registrationId)
        precondition(policy.remainingSeconds(now) == 900)
        precondition(!policy.canResend(now))
        precondition(policy.resendSeconds(now.addingTimeInterval(59)) == 1)
        precondition(policy.canResend(now.addingTimeInterval(60)))
        precondition(policy.canConfirm("12345678", now: now))
        precondition(!policy.canConfirm("1234567", now: now))
        precondition(!policy.canConfirm("１２３４５６７８", now: now))
        precondition(!policy.canConfirm("1234567a", now: now))
        precondition(!policy.canConfirm("12345678", now: now.addingTimeInterval(900)))
        precondition(!policy.canResend(now.addingTimeInterval(900)))
        let renewed = NativeRegistrationPending(registrationId: pending.registrationId,
            expiresAt: formatter.string(from: now.addingTimeInterval(960)))
        policy.update(renewed, now: now.addingTimeInterval(60))
        precondition(policy.remainingSeconds(now.addingTimeInterval(60)) == 900)
        precondition(!policy.canResend(now.addingTimeInterval(60)))
        policy.clear()
        precondition(policy.pending == nil)
        precondition(!policy.canConfirm("12345678", now: now))
        print("Native registration logic: pending, eight digits, expiry, resend cooldown and return passed")
    }
}
