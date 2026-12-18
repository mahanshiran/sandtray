import XCTest

final class SandtrayPhysicalQA: XCTestCase {
    private let sandtray = XCUIApplication(bundleIdentifier: "com.mahanshiran.sandtray")

    private func checkpoint(_ name: String) {
        let attachment = XCTAttachment(screenshot: sandtray.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
        print("SANDTRAY_QA \(Date().ISO8601Format()) \(name)")
    }

    func testAllowStagingLocalNetwork() throws {
        let qa = XCUIApplication(bundleIdentifier: "com.mahanshiran.sandtray.physicaltest")
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        qa.activate()
        let alert = springboard.alerts.firstMatch
        XCTAssertTrue(alert.waitForExistence(timeout: 15))
        let text = alert.staticTexts.allElementsBoundByIndex.map { $0.label }.joined(separator: " ").lowercased()
        XCTAssertTrue(text.contains("sandtray") && (text.contains("local network") || text.contains("本地网络")))
        let allow = alert.buttons.matching(NSPredicate(format: "label IN %@", ["Allow", "允许", "好", "OK"])).firstMatch
        XCTAssertTrue(allow.exists)
        allow.tap()
    }

    func testBackgroundResumeAndRelaunch() throws {
        continueAfterFailure = false
        sandtray.activate()
        XCTAssertTrue(sandtray.wait(for: .runningForeground, timeout: 30))
        checkpoint("foreground")
        XCUIDevice.shared.press(.home)
        let backgrounded = XCTNSPredicateExpectation(
            predicate: NSPredicate { _, _ in
                [.runningBackground, .runningBackgroundSuspended].contains(self.sandtray.state)
            }, object: nil)
        XCTAssertEqual(XCTWaiter.wait(for: [backgrounded], timeout: 15), .completed)
        print("SANDTRAY_QA \(Date().ISO8601Format()) background")
        let started = ProcessInfo.processInfo.systemUptime
        while ProcessInfo.processInfo.systemUptime - started < 60 {
            XCTAssertNotEqual(sandtray.state, .runningForeground)
            Thread.sleep(forTimeInterval: 1)
        }
        let previous = sandtray.state
        sandtray.activate()
        XCTAssertTrue(sandtray.wait(for: .runningForeground, timeout: 30))
        checkpoint("resumed-from-\(previous.rawValue)")
        sandtray.terminate()
        XCTAssertTrue(sandtray.wait(for: .notRunning, timeout: 15))
        print("SANDTRAY_QA \(Date().ISO8601Format()) terminated")
        sandtray.launch()
        XCTAssertTrue(sandtray.wait(for: .runningForeground, timeout: 30))
        Thread.sleep(forTimeInterval: 8)
        XCTAssertEqual(sandtray.state, .runningForeground)
        checkpoint("relaunched")
    }
}
