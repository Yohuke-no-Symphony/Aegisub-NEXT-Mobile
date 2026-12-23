import XCTest

@MainActor
final class SpeechAndRichTextUITests: XCTestCase {
    private func start(english: Bool = false) -> XCUIApplication {
        let app = XCUIApplication()
        app.launchArguments = ["--parity-ui-testing", "-AppleLanguages", english ? "(en)" : "(zh-Hans)",
                               "-AppleLocale", english ? "en_US" : "zh_CN"]
        XCUIDevice.shared.orientation = .portrait
        app.launch()
        let create = app.buttons["welcome.new"]
        XCTAssertTrue(create.waitForExistence(timeout: 12))
        create.tap()
        XCTAssertTrue(app.descendants(matching: .any)["workbench.preview"].firstMatch.waitForExistence(timeout: 8))
        return app
    }

    private func showToolbarAction(_ name: String, app: XCUIApplication) {
        let button = app.buttons[name].firstMatch
        if !button.isHittable {
            app.scrollViews["workbench.subtitles"].firstMatch.swipeLeft()
        }
        XCTAssertTrue(button.waitForExistence(timeout: 5))
        button.tap()
    }

    private func capture(_ title: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = title
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    func testSpeechEntryRetainsPreviewAndMode() {
        verifySpeechEntry(englishLandscape: false)
    }

    func testSpeechEntryInEnglishLandscape() {
        verifySpeechEntry(englishLandscape: true)
    }

    func testSpeechSettingsAndInstalledModels() {
        let app = start()
        defer { app.terminate() }
        func openSettings() {
            app.buttons["workbench.project"].tap()
            app.buttons["workbench.settings"].tap()
            let link = app.descendants(matching: .any)["settings.speechAnalysis"].firstMatch
            XCTAssertTrue(link.waitForExistence(timeout: 5))
            link.tap()
        }
        openSettings()
        let controls = app.descendants(matching: .any)
        let device = controls["speech.device.koumori"].firstMatch
        XCTAssertTrue(device.waitForExistence(timeout: 5))
        #if targetEnvironment(simulator)
        func selection(_ control: XCUIElement) -> String {
            control.label + (control.value as? String ?? "")
        }
        if selection(device).contains("默认") {
            device.tap()
            app.buttons["CPU"].firstMatch.tap()
            XCTAssertTrue(selection(device).contains("CPU"))
            app.terminate()
            app.launch()
            XCTAssertTrue(app.buttons["welcome.new"].waitForExistence(timeout: 8))
            app.buttons["welcome.new"].tap()
            openSettings()
            XCTAssertTrue(device.waitForExistence(timeout: 5))
            XCTAssertTrue(selection(device).contains("CPU"))
            device.tap()
            app.buttons["默认"].firstMatch.tap()
        }
        #endif
        let models = controls["speech.models"].firstMatch
        XCTAssertTrue(models.waitForExistence(timeout: 5))
        models.tap()
        let tabs = app.segmentedControls.firstMatch
        XCTAssertTrue(tabs.buttons["可安装"].waitForExistence(timeout: 5))
        XCTAssertTrue(tabs.buttons["可安装"].isSelected)
        capture("speech-available-models")
        tabs.buttons["已安装"].tap()
        XCTAssertTrue(tabs.buttons["已安装"].isSelected)
    }

    private func verifySpeechEntry(englishLandscape: Bool) {
        let app = start(english: englishLandscape)
        defer {
            app.terminate()
            XCUIDevice.shared.orientation = .portrait
        }
        if englishLandscape { XCUIDevice.shared.orientation = .landscapeLeft }
        let compact = app.buttons["phone.more"].exists
        if compact {
            app.buttons["phone.more"].tap()
            let speech = app.buttons["workbench.more.speechAnalysis"]
            let list = app.collectionViews.firstMatch
            for _ in 0..<4 {
                if speech.exists && speech.isHittable { break }
                let anchor = list.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8))
                let end = list.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.35))
                anchor.press(forDuration: 0.1, thenDragTo: end, withVelocity: .slow, thenHoldForDuration: 0.3)
            }
            XCTAssertTrue(speech.waitForExistence(timeout: 4))
            speech.tap()
        } else {
            app.buttons["dock.subtitles"].tap()
            showToolbarAction("subtitles.speechAnalysis", app: app)
        }
        let analyze = app.buttons["speechAnalysis.analyze"].firstMatch
        XCTAssertTrue(analyze.waitForExistence(timeout: 5))
        XCTAssertFalse(analyze.isEnabled)
        let modes = app.segmentedControls["speechAnalysis.mode"].firstMatch
        let speakers = modes.buttons[englishLandscape ? "Speakers" : "多人声"]
        let transcription = modes.buttons[englishLandscape ? "Transcription" : "转写"]
        XCTAssertTrue(speakers.waitForExistence(timeout: 5))
        speakers.tap()
        XCTAssertTrue(app.buttons["speechAnalysis.target"].firstMatch.waitForExistence(timeout: 5))
        transcription.tap()
        let preview = app.descendants(matching: .any)["workbench.preview"].firstMatch
        XCTAssertTrue(preview.exists)
        if compact && englishLandscape {
            XCTAssertLessThanOrEqual(preview.frame.maxX, modes.frame.minX)
            XCTAssertGreaterThan(app.buttons["phone.more"].frame.minY - analyze.frame.maxY, 100)
        }
        capture("speech-transcription")
        app.buttons[compact ? "phone.subtitles" : "dock.subtitles"].tap()
        showToolbarAction("subtitles.speechAnalysis", app: app)
        XCTAssertTrue(transcription.isSelected)
        app.buttons["speechAnalysis.settings"].tap()
        XCTAssertTrue(app.navigationBars[englishLandscape ? "Speech Analysis" : "语音分析"].firstMatch
            .waitForExistence(timeout: 5))
        capture("speech-settings")
    }

    func testEmptyCueCanSetTypingStyleAndReopen() {
        let app = start()
        defer { app.terminate() }
        if app.buttons["phone.subtitles"].exists { app.buttons["phone.subtitles"].tap() }
        app.buttons["subtitles.add"].tap()
        showToolbarAction("subtitles.details", app: app)
        let bold = app.buttons["subtitles.rich.bold"].firstMatch
        XCTAssertTrue(bold.waitForExistence(timeout: 5))
        XCTAssertTrue(bold.isEnabled)
        bold.tap()
        XCTAssertTrue(bold.isSelected)
        let field = app.textViews["subtitles.rich.text"].firstMatch
        field.tap()
        field.typeText("AA")
        XCTAssertEqual(field.value as? String, "AA")
        XCTAssertTrue(bold.isSelected)
        capture("rich-styled-input")
        app.navigationBars.buttons["完成"].firstMatch.tap()
        showToolbarAction("subtitles.details", app: app)
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        XCTAssertEqual(field.value as? String, "AA")
        app.buttons["subtitles.rich.selectAll"].tap()
        XCTAssertTrue(bold.isSelected)
        // Leave no recovery draft behind for the next test in this test run.
        app.navigationBars.buttons["完成"].firstMatch.tap()
        app.buttons["workbench.project"].tap()
        app.buttons["新建工程"].firstMatch.tap()
        app.buttons["放弃修改"].firstMatch.tap()
        XCTAssertTrue(app.buttons["subtitles.add"].firstMatch.waitForExistence(timeout: 5))
    }
}
