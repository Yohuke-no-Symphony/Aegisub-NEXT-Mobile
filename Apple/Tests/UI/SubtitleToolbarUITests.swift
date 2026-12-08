import XCTest

@MainActor
final class SubtitleToolbarUITests: XCTestCase {
    func testPhoneToolbarScrollRevealsPrimaryActionsAndTools() throws {
        let app = XCUIApplication()
        app.launchArguments = ["--parity-ui-testing", "-AppleLanguages", "(zh-Hans)", "-AppleLocale", "zh_CN"]
        XCUIDevice.shared.orientation = .portrait
        app.launch()
        defer { app.terminate() }

        let create = app.buttons["welcome.new"]
        if create.waitForExistence(timeout: 5) { create.tap() }
        let subtitles = app.buttons["phone.subtitles"]
        XCTAssertTrue(subtitles.waitForExistence(timeout: 10))
        subtitles.tap()

        let toolbar = app.scrollViews["workbench.subtitles"]
        XCTAssertTrue(toolbar.waitForExistence(timeout: 5))
        let addButton = toolbar.buttons["subtitles.add"]
        XCTAssertTrue(addButton.isHittable)
        XCTAssertEqual(addButton.frame.width, addButton.frame.height, accuracy: 1)
        let more = toolbar.descendants(matching: .any)["subtitles.tools"].firstMatch
        XCTAssertGreaterThan(more.frame.maxX, toolbar.frame.maxX)
        let initial = XCTAttachment(screenshot: app.screenshot())
        initial.name = "iphone-subtitle-toolbar"
        initial.lifetime = .keepAlways
        add(initial)

        toolbar.swipeLeft()
        let times = toolbar.buttons["subtitles.showTimes"]
        let duration = toolbar.buttons["subtitles.showDuration"]
        XCTAssertLessThanOrEqual(more.frame.maxX, toolbar.frame.maxX + 1)
        XCTAssertTrue(times.isHittable)
        XCTAssertTrue(duration.isHittable)
        XCTAssertTrue(more.isHittable)
    }
}
