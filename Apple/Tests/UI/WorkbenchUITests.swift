import XCTest

@MainActor
final class WorkbenchUITests: XCTestCase {
    func testWelcomeCreatesWorkspaceWithPreviewAndCanOpenExport() {
        let app = createProjectFromWelcome()
        XCTAssertTrue(app.descendants(matching: .any)["workbench.preview"].firstMatch.waitForExistence(timeout: 12))
        attachScreenshot("Workbench", app: app)
        let export = app.buttons["workbench.export"]
        XCTAssertTrue(export.waitForExistence(timeout: 5))
        export.tap()
        XCTAssertTrue(app.descendants(matching: .any)["export.sheet"].firstMatch.waitForExistence(timeout: 5))
    }

    func testPanelNavigationForDeviceFamily() {
        let app = createProjectFromWelcome()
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
        let app = createProjectFromWelcome()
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

    func testAudioTrackGripResizesOnlyItsTrackAndSurvivesHidingIt() {
        let app = createProjectFromWelcome()
        let timelineTab = app.buttons["phone.timeline"]
        if timelineTab.exists { timelineTab.tap() }
        let waveform = app.descendants(matching: .any)["timeline.audio.waveform"].firstMatch
        let spectrogram = app.descendants(matching: .any)["timeline.audio.spectrogram"].firstMatch
        let spectrumToggle = app.buttons["timeline.spectrogram.toggle"]
        XCTAssertTrue(waveform.waitForExistence(timeout: 5))
        if !spectrogram.exists { spectrumToggle.tap() }
        XCTAssertTrue(spectrogram.waitForExistence(timeout: 5))

        let initialWaveform = waveform.value as? String
        let initialSpectrogram = spectrogram.value as? String
        let grip = spectrogram.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 1)).withOffset(CGVector(dx: 0, dy: -5))
        grip.press(forDuration: 0.03, thenDragTo: grip.withOffset(CGVector(dx: 0, dy: 28)))
        let adjusted = XCTNSPredicateExpectation(predicate: NSPredicate(format: "value != %@", initialSpectrogram ?? ""), object: spectrogram)
        wait(for: [adjusted], timeout: 5)
        let resizedSpectrogram = spectrogram.value as? String
        XCTAssertNotEqual(resizedSpectrogram, initialSpectrogram)
        XCTAssertEqual(waveform.value as? String, initialWaveform)

        spectrumToggle.tap()
        XCTAssertFalse(spectrogram.exists)
        spectrumToggle.tap()
        XCTAssertTrue(spectrogram.waitForExistence(timeout: 5))
        XCTAssertEqual(spectrogram.value as? String, resizedSpectrogram)
    }

    private func createProjectFromWelcome() -> XCUIApplication {
        let app = XCUIApplication()
        app.launch()
        let create = app.buttons["welcome.new"]
        XCTAssertTrue(create.waitForExistence(timeout: 12))
        XCTAssertFalse(app.descendants(matching: .any)["workbench.preview"].firstMatch.exists)
        create.tap()
        return app
    }

    private func attachScreenshot(_ name: String, app: XCUIApplication) {
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
