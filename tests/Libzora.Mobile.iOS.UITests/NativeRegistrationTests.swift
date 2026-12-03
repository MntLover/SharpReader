import XCTest

/// Host outboxes are opt-in and read-only. Missing configuration explicitly
/// skips real-server scenarios, not the memory-only registration UI regression.
struct RegistrationTestOutbox {
    let root: URL
    init(region: String) throws {
        guard let path = ProcessInfo.processInfo.environment["LIBZORA_TEST_OUTBOX_" + region],
              FileManager.default.isReadableFile(atPath: path) else {
            throw XCTSkip("Configure a read-only Development outbox path for this region to run real-server registration.")
        }
        root = URL(fileURLWithPath: path, isDirectory: true)
    }
    func snapshot() -> Set<String> {
        Set((try? FileManager.default.contentsOfDirectory(atPath: root.path)) ?? [])
    }
    func newCode(since baseline: Set<String>) -> String? {
        for name in snapshot().subtracting(baseline).sorted() where name.hasSuffix(".json") {
            guard let data = try? Data(contentsOf: root.appendingPathComponent(name)),
                  let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let body = (json["body"] ?? json["textBody"]) as? String,
                  let range = body.range(of: "(?<![0-9])[0-9]{8}(?![0-9])", options: .regularExpression) else { continue }
            return String(body[range])
        }
        return nil
    }
}

/// Run against an isolated Debug preview bundle. The opt-in backend is memory
/// only; no outbox, live service, account, session token or entitlement is used.
final class NativeRegistrationTests: XCTestCase {
    private var app: XCUIApplication!
    override func setUp() {
        super.setUp()
        continueAfterFailure = false
        app = XCUIApplication()
        app.launchArguments = ["--libzora-disable-restore", "--libzora-skip-onboarding",
            "--libzora-enable-registration", "--libzora-test-registration"]
        app.launch()
    }
    override func tearDown() { app.terminate(); super.tearDown() }

    func testPendingWrongCodeReturnAndConfirmOnlyThenSignsIn() {
        app.tabBars.buttons["我的"].tap()
        app.buttons["profile.account"].tap()
        let mode = app.segmentedControls["account.mode"]
        XCTAssertTrue(mode.waitForExistence(timeout: 15))
        mode.buttons["注册"].tap()
        fill("reader@example.invalid")
        reveal(app.buttons["account.submit"]); app.buttons["account.submit"].tap()
        let code = app.textFields["account.registration.code"]
        XCTAssertTrue(code.waitForExistence(timeout: 15))
        XCTAssertFalse(app.staticTexts["account.email.verified"].exists)
        XCTAssertFalse(app.buttons["account.registration.resend"].isEnabled)
        code.tap(); code.typeText("00000000"); dismissKeyboard()
        app.buttons["account.registration.confirm"].tap()
        let status = app.staticTexts["account.status"]
        XCTAssertTrue(status.waitForExistence(timeout: 10))
        XCTAssertTrue(wait { status.label.contains("注册验证码不正确") })
        XCTAssertFalse(app.staticTexts["account.email.verified"].exists)
        app.buttons["account.registration.back"].tap()
        XCTAssertTrue(app.textFields["account.emailField"].waitForExistence(timeout: 10))
        let email = app.textFields["account.emailField"]
        XCTAssertEqual(email.value as? String, "reader@example.invalid")
        email.tap(); email.press(forDuration: 1)
        if app.menuItems["全选"].exists { app.menuItems["全选"].tap() }
        else if app.menuItems["Select All"].exists { app.menuItems["Select All"].tap() }
        email.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: 254))
        email.typeText("changed@example.invalid"); dismissKeyboard()
        fillPasswords()
        reveal(app.buttons["account.submit"]); app.buttons["account.submit"].tap()
        XCTAssertTrue(code.waitForExistence(timeout: 15))
        code.tap(); code.typeText("12345678"); dismissKeyboard()
        app.buttons["account.registration.confirm"].tap()
        XCTAssertTrue(app.staticTexts["account.email.verified"].waitForExistence(timeout: 15))
        XCTAssertFalse(app.textFields["account.registration.code"].exists)
    }

    private func fill(_ email: String) {
        let field = app.textFields["account.emailField"]
        field.tap(); field.typeText(email); dismissKeyboard()
        let user = app.textFields["account.usernameField"]
        user.tap(); user.typeText("registration_test"); dismissKeyboard()
        fillPasswords()
    }
    private func fillPasswords() {
        for id in ["account.password", "account.confirmation"] {
            let field = app.secureTextFields[id]; reveal(field); field.tap()
            field.typeText("fictional-ui-password"); dismissKeyboard()
        }
    }
    private func dismissKeyboard() {
        if app.buttons["完成"].exists { app.buttons["完成"].tap() }
        else if app.buttons["Done"].exists { app.buttons["Done"].tap() }
    }
    private func reveal(_ element: XCUIElement) {
        for _ in 0..<6 { if element.isHittable { return }; app.swipeUp() }
    }
    private func wait(_ predicate: @escaping () -> Bool) -> Bool {
        let expectation = XCTNSPredicateExpectation(predicate: NSPredicate { _, _ in predicate() }, object: nil)
        return XCTWaiter.wait(for: [expectation], timeout: 10) == .completed
    }
}
