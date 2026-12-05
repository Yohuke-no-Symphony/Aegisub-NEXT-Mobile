import XCTest

@MainActor
final class WorkbenchUITests: XCTestCase {
    func testWorkspaceStartsWithPreviewAndCanOpenExport() {
        let app = XCUIApplication()
        app.launch()
        XCTAssertTrue(app.descendants(matching: .any)["workbench.preview"].firstMatch.waitForExistence(timeout: 12))
        attachScreenshot("Workbench", app: app)
        let export = app.buttons["workbench.export"]
        XCTAssertTrue(export.waitForExistence(timeout: 5))
        export.tap()
        XCTAssertTrue(app.descendants(matching: .any)["export.sheet"].firstMatch.waitForExistence(timeout: 5))
    }

    func testPanelNavigationForDeviceFamily() {
        let app = XCUIApplication()
        app.launch()
        let phoneStyles = app.buttons["phone.styles"]
        if phoneStyles.waitForExistence(timeout: 3) {
            phoneStyles.tap()
            XCTAssertTrue(app.descendants(matching: .any)["styles.panel"].firstMatch.waitForExistence(timeout: 5))
            XCTAssertTrue(app.descendants(matching: .any)["workbench.preview"].firstMatch.exists)
            attachScreenshot("Compact Styles", app: app)
        } else {
            XCTAssertTrue(app.descendants(matching: .any)["workbench.timeline"].firstMatch.waitForExistence(timeout: 5))
            XCTAssertTrue(app.buttons["workbench.layouts"].firstMatch.exists)
        }
    }

    func testSettingsAndTaskCenterOpenFromWorkbench() {
        let app = XCUIApplication()
        app.launch()
        let project = app.descendants(matching: .any)["workbench.project"].firstMatch
        XCTAssertTrue(project.waitForExistence(timeout: 12))
        project.tap()
        let settings = app.descendants(matching: .any)["workbench.settings"].firstMatch
        XCTAssertTrue(settings.waitForExistence(timeout: 5))
        settings.tap()
        XCTAssertTrue(app.descendants(matching: .any)["settings.sheet"].firstMatch.waitForExistence(timeout: 5))
        attachScreenshot("Settings", app: app)

        app.buttons["settings.close"].tap()
        XCTAssertTrue(project.waitForExistence(timeout: 5))
        project.tap()
        let tasks = app.descendants(matching: .any)["workbench.tasks"].firstMatch
        XCTAssertTrue(tasks.waitForExistence(timeout: 5))
        tasks.tap()
        XCTAssertTrue(app.descendants(matching: .any)["tasks.sheet"].firstMatch.waitForExistence(timeout: 5))
    }

    private func attachScreenshot(_ name: String, app: XCUIApplication) {
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
