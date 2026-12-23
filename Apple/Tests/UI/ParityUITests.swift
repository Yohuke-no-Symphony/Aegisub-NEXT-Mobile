import UIKit
import XCTest

@MainActor
final class ParityUITests: XCTestCase {
    private var windowViewport: [Double] = []

    func testEnglishPortrait() throws {
        try captureWorkbench(orientation: .portrait, language: "en", locale: "en_US")
    }

    func testEnglishLandscape() throws {
        try captureWorkbench(orientation: .landscapeLeft, language: "en", locale: "en_US")
    }

    func testChinesePortrait() throws {
        try captureWorkbench(orientation: .portrait, language: "zh-Hans", locale: "zh_CN")
    }

    func testChineseLandscape() throws {
        try captureWorkbench(orientation: .landscapeLeft, language: "zh-Hans", locale: "zh_CN")
    }

    private func captureWorkbench(orientation: UIDeviceOrientation, language: String, locale: String) throws {
        XCUIDevice.shared.orientation = .portrait
        let app = XCUIApplication()
        app.launchArguments = ["--parity-ui-testing", "-AppleLanguages", "(\(language))", "-AppleLocale", locale]
        app.launch()
        defer {
            app.terminate()
            XCUIDevice.shared.orientation = .portrait
        }
        let create = try element("welcome.new", in: app)
        try orient(app, to: orientation)
        XCTAssertEqual(create.label.lowercased(), language == "en" ? "new project" : "新建工程")
        try capture("welcome", in: app, orientation: orientation, identifiers: ["welcome.new", "welcome.open"])
        try element("welcome.library", in: app).tap()
        try capture("library", in: app, orientation: orientation,
                    identifiers: ["library.close", "library.styles", "library.effects", "library.transfer"],
                    viewportID: "parity.library")
        try element("library.voices", in: app).tap()
        try capture("libraryvoices", in: app, orientation: orientation,
                    identifiers: ["library.close", "library.voices", "library.voice.create"],
                    viewportID: "parity.library")
        try element("library.videoPresets", in: app).tap()
        try capture("libraryvideopresets", in: app, orientation: orientation,
                    identifiers: ["library.close", "library.videoPresets", "library.new.videoPreset"],
                    viewportID: "parity.library")
        try element("library.close", in: app).tap()
        create.tap()

        _ = try element("workbench.preview", in: app)
        let compact = app.buttons["phone.styles"].exists
        let panelSelector = compact ? "phone.styles" : "dock.styles"
        let anchors = ["workbench.project", "workbench.export", "workbench.preview", "workbench.timeline", "transport.play", "transport.loop"]
        try capture("workbench", in: app, orientation: orientation, identifiers: anchors + [compact ? "phone.timeline" : "workbench.layouts"])
        try element(panelSelector, in: app).tap()
        try capture("styles", in: app, orientation: orientation, identifiers: ["workbench.preview", "styles.panel", panelSelector])
        try checkLibraryImport("styles", title: language == "en" ? "Style Library" : "样式库", in: app)

        let effectsSelector = compact ? "phone.effects" : "dock.effects"
        try element(effectsSelector, in: app).tap()
        try capture("effects", in: app, orientation: orientation, identifiers: ["workbench.preview", "effects.panel", effectsSelector])
        try checkLibraryImport("effects", title: language == "en" ? "Effect Library" : "特效库", in: app)

        try element("workbench.project", in: app).tap()
        try element("workbench.library", in: app).tap()
        try captureLibraryDetails(in: app, orientation: orientation)

        try element("workbench.export", in: app).tap()
        try capture("export", in: app, orientation: orientation, identifiers: ["export.sheet", "export.close"])
        try element("export.close", in: app).tap()

        try element("workbench.project", in: app).tap()
        try element("workbench.settings", in: app).tap()
        try capture("settings", in: app, orientation: orientation, identifiers: ["settings.sheet", "settings.close"])
        try element("settings.appearance", in: app).tap()
        try capture("settingdetails", in: app, orientation: orientation,
                    identifiers: ["settings.sheet", "settings.appearance.language", "settings.timeline.drag.offset"], modal: "settings")
        app.navigationBars.buttons.firstMatch.tap()
        try reveal("settings.speechAnalysis", in: app).tap()
        try capture("speechsettings", in: app, orientation: orientation,
                    identifiers: ["settings.sheet", "speech.device.koumori"], modal: "settings")
        app.navigationBars.buttons.firstMatch.tap()
        try element("settings.close", in: app).tap()

        if compact && orientation.isLandscape {
            try element("workbench.tasks.active", in: app).tap()
        } else {
            try element("workbench.project", in: app).tap()
            try element("workbench.tasks", in: app).tap()
        }
        try capture("tasks", in: app, orientation: orientation, identifiers: ["tasks.sheet", "tasks.close"])
    }

    private func checkLibraryImport(_ panel: String, title: String, in app: XCUIApplication) throws {
        let identifier = "\(panel).library"
        let label = app.descendants(matching: .any).matching(identifier: identifier).firstMatch
        let tab = label.exists && label.isHittable ? label : app.segmentedControls.buttons[title].firstMatch
        guard tab.exists || tab.waitForExistence(timeout: 5) else {
            throw ParityUIError.missingElement(identifier)
        }
        tab.tap()
        try element("\(panel).import", in: app).tap()
        _ = try element("library.import", in: app)
        try element("library.close", in: app).tap()
    }

    private func captureLibraryDetails(in app: XCUIApplication, orientation: UIDeviceOrientation) throws {
        try element("library.styles", in: app).tap()
        try element("library.new.style", in: app).tap()
        _ = try element("library.style.preview", in: app)
        _ = try reveal("library.style.format", in: app)
        let name = try element("library.name", in: app)
        name.tap()
        name.typeText("Parity style")
        try element("library.save", in: app).tap()

        try element("library.effects", in: app).tap()
        try element("library.new.effect", in: app).tap()
        try capture("libraryeditor", in: app, orientation: orientation,
                    identifiers: ["library.back", "library.name", "library.source"],
                    viewportID: "parity.library")
        try element("library.back", in: app).tap()

        try reveal("library.builtin.fadein", in: app).tap()
        let play = try reveal("library.preview.play", in: app)
        let ready = XCTNSPredicateExpectation(predicate: NSPredicate(format: "enabled == true"), object: play)
        XCTAssertEqual(XCTWaiter.wait(for: [ready], timeout: 8), .completed)
        try reveal("library.preview.position", in: app).adjust(toNormalizedSliderPosition: 0.5)
        try capture("librarypreview", in: app, orientation: orientation,
                    identifiers: ["library.back", "library.preview.frame", "library.preview.play"],
                    viewportID: "parity.library")
        try element("library.back", in: app).tap()

        try element("library.transfer", in: app).tap()
        try element("library.export", in: app).tap()
        try element("library.export.all", in: app).tap()
        XCTAssertTrue(try element("library.export.save", in: app).isEnabled)
        try capture("libraryexport", in: app, orientation: orientation,
                    identifiers: ["library.back", "library.export.all", "library.export.save"],
                    viewportID: "parity.library")
        try element("library.back", in: app).tap()
        try element("library.close", in: app).tap()
    }

    private func orient(_ app: XCUIApplication, to orientation: UIDeviceOrientation) throws {
        XCUIDevice.shared.orientation = orientation
        let landscape = orientation.isLandscape
        let expectation = XCTNSPredicateExpectation(predicate: NSPredicate { _, _ in
            hasOrientation(app.frame.size, landscape: landscape)
        }, object: nil)
        guard XCTWaiter.wait(for: [expectation], timeout: 12) == .completed else {
            let screenshot = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
            screenshot.name = "orientation-failure"
            screenshot.lifetime = .keepAlways
            add(screenshot)
            throw ParityUIError.unexpectedOrientation("welcome", landscape: landscape, size: app.frame.size)
        }
    }

    private func element(_ identifier: String, in app: XCUIApplication) throws -> XCUIElement {
        let element = app.descendants(matching: .any).matching(identifier: identifier).firstMatch
        guard element.exists || element.waitForExistence(timeout: 12) else {
            throw ParityUIError.missingElement(identifier)
        }
        return element
    }

    private func reveal(_ identifier: String, in app: XCUIApplication) throws -> XCUIElement {
        let target = app.descendants(matching: .any).matching(identifier: identifier).firstMatch
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.85, dy: 0.83))
        let end = app.coordinate(withNormalizedOffset: CGVector(dx: 0.85, dy: 0.35))
        for _ in 0..<5 {
            if target.exists {
                let frame = target.frame
                if target.isHittable || (!frame.isEmpty && app.frame.contains(frame)) { return target }
            }
            start.press(forDuration: 0.05, thenDragTo: end)
        }
        let screenshot = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        screenshot.name = "missing-\(identifier)"
        screenshot.lifetime = .keepAlways
        add(screenshot)
        throw ParityUIError.missingElement(identifier)
    }

    private func capture(_ name: String, in app: XCUIApplication, orientation: UIDeviceOrientation,
                         identifiers: [String], modal: String? = nil, viewportID: String? = nil) throws {
        let positions = try identifiers.map { identifier in
            let nativeID = switch identifier {
            case "effects.panel": "workbench.effects"
            case "settings.timeline.drag.offset": "settings.timeline.dragOffsetTooltip"
            default: identifier
            }
            let control = try element(nativeID, in: app)
            let bounds = switch identifier {
            case "workbench.preview": try element("parity.preview", in: app).frame
            case "workbench.timeline": try element("parity.timeline", in: app).frame
            default: control.frame
            }
            return (identifier, rectangle(bounds))
        }
        let frame = app.frame
        let landscape = orientation.isLandscape
        guard hasOrientation(frame.size, landscape: landscape) else {
            throw ParityUIError.unexpectedOrientation(name, landscape: landscape, size: frame.size)
        }
        let workbenchStates = ["welcome", "workbench", "styles", "effects"]
        let viewportIdentifier = viewportID ?? (workbenchStates.contains(name) ? "parity.screen" : "\(modal ?? name).sheet")
        let viewport = try rectangle(element(viewportIdentifier, in: app).frame)
        if workbenchStates.contains(name) { windowViewport = viewport }
        let capture = XCUIScreen.main.screenshot()
        guard let pixels = UIImage(data: capture.pngRepresentation)?.cgImage else {
            throw ParityUIError.invalidScreenshot(name)
        }
        let rawSize = CGSize(width: pixels.width, height: pixels.height)
        let normalizedFramebuffer = !hasOrientation(rawSize, landscape: landscape)
        let screenshotSize = normalizedFramebuffer
            ? CGSize(width: rawSize.height, height: rawSize.width) : rawSize
        let scaleX = screenshotSize.width / frame.width
        let scaleY = screenshotSize.height / frame.height
        guard abs(scaleX - scaleY) <= 0.01, !normalizedFramebuffer || landscape else {
            throw ParityUIError.unexpectedOrientation(name, landscape: landscape, size: rawSize)
        }
        let image: UIImage
        if normalizedFramebuffer {
            let rawAttachment = XCTAttachment(screenshot: capture)
            rawAttachment.name = "raw-\(name)-framebuffer"
            rawAttachment.lifetime = .keepAlways
            add(rawAttachment)

            let transform: UIImage.Orientation = orientation == .landscapeLeft ? .left : .right
            let sideways = UIImage(cgImage: pixels, scale: 1, orientation: transform)
            let format = UIGraphicsImageRendererFormat()
            format.scale = 1
            image = UIGraphicsImageRenderer(size: screenshotSize, format: format).image { _ in
                sideways.draw(in: CGRect(origin: .zero, size: screenshotSize))
            }
        } else {
            image = UIImage(cgImage: pixels)
        }
        guard let png = image.pngData() else { throw ParityUIError.invalidScreenshot(name) }
        let screenshot = XCTAttachment(data: png, uniformTypeIdentifier: "public.png")
        let structure = Snapshot(screen: rectangle(frame), viewport: viewport, windowViewport: windowViewport,
                                 nodes: Dictionary(uniqueKeysWithValues: positions),
                                 orientation: landscape ? "landscape" : "portrait",
                                 screenshotPixels: [Int(screenshotSize.width), Int(screenshotSize.height)],
                                 rawFramebufferPixels: [pixels.width, pixels.height],
                                 normalizedFramebuffer: normalizedFramebuffer)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        let geometry = XCTAttachment(data: try encoder.encode(structure), uniformTypeIdentifier: "public.json")
        geometry.name = "parity-\(name)-structure"
        geometry.lifetime = .keepAlways
        add(geometry)

        screenshot.name = "parity-\(name)-screenshot"
        screenshot.lifetime = .keepAlways
        add(screenshot)
    }

    private func rectangle(_ frame: CGRect) -> [Double] {
        [Double(frame.minX), Double(frame.minY), Double(frame.width), Double(frame.height)]
    }
}

private func hasOrientation(_ size: CGSize, landscape: Bool) -> Bool {
    size.width > 0 && size.height > 0 && (landscape ? size.width > size.height : size.height > size.width)
}

private struct Snapshot: Encodable {
    let screen: [Double]
    let viewport: [Double]
    let windowViewport: [Double]
    let nodes: [String: [Double]]
    let orientation: String
    let screenshotPixels: [Int]
    let rawFramebufferPixels: [Int]
    let normalizedFramebuffer: Bool
    let pixelsPerUnit = 1
}

private enum ParityUIError: LocalizedError {
    case missingElement(String)
    case unexpectedOrientation(String, landscape: Bool, size: CGSize)
    case invalidScreenshot(String)

    var errorDescription: String? {
        switch self {
        case .missingElement(let identifier):
            "找不到验收控件 \(identifier)"
        case .unexpectedOrientation(let scene, let landscape, let size):
            "\(scene) 应为\(landscape ? "横屏" : "竖屏")，实际尺寸为 \(size.width)×\(size.height)"
        case .invalidScreenshot(let scene):
            "\(scene) 的截图无法编码为 PNG"
        }
    }
}
