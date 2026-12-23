import XCTest

@MainActor
final class VideoPresetLibraryUITests: XCTestCase {
    func testLibraryPresetCanBeSelectedFromVideoExport() {
        let app = XCUIApplication()
        app.launchArguments = ["--parity-ui-testing", "-AppleLanguages", "(zh-Hans)", "-AppleLocale", "zh_CN"]
        app.launch()
        defer { app.terminate() }
        XCTAssertTrue(app.buttons["welcome.library"].waitForExistence(timeout: 12))
        app.buttons["welcome.library"].tap()
        app.buttons["library.videoPresets"].tap()
        app.buttons["library.new.videoPreset"].tap()
        let name = app.textFields["library.name"].firstMatch
        XCTAssertTrue(name.waitForExistence(timeout: 5))
        name.tap()
        let preset = "SDR" + String(UUID().uuidString.prefix(6))
        name.typeText(preset)
        app.buttons["library.save"].tap()
        XCTAssertTrue(app.buttons[preset].waitForExistence(timeout: 5))
        app.buttons["library.close"].tap()
        app.buttons["welcome.new"].tap()
        XCTAssertTrue(app.buttons["workbench.export"].waitForExistence(timeout: 8))
        app.buttons["workbench.export"].tap()
        app.segmentedControls.buttons["视频压制"].firstMatch.tap()
        let picker = app.descendants(matching: .any)["export.videoPreset"].firstMatch
        XCTAssertTrue(picker.waitForExistence(timeout: 6))
        picker.tap()
        XCTAssertTrue(app.buttons[preset].waitForExistence(timeout: 5))
        app.buttons[preset].tap()
        let applied = expectation(for: NSPredicate(format: "value == %@", preset), evaluatedWith: picker)
        wait(for: [applied], timeout: 5)
    }
}
