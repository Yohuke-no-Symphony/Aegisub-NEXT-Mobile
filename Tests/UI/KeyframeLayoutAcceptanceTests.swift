import UIKit
import XCTest

@MainActor
final class KeyframeLayoutAcceptanceTests: XCTestCase {
    func testEditKeyframeBesideValues() throws {
        continueAfterFailure = false
        let app = XCUIApplication()
        app.launchArguments = ["-AppleLanguages", "(zh-Hans)", "-AppleLocale", "zh_CN"]
        app.launch()
        defer { app.terminate() }

        let phone = UIDevice.current.userInterfaceIdiom == .phone
        let tabs = app.buttons["phone.subtitles"].waitForExistence(timeout: 3) ? "phone." : "dock."
        try tap(app.buttons[tabs + "subtitles"])
        try tap(control(app.buttons, id: "subtitles.add", labels: ["添加字幕", "Add subtitle"]))
        let editor = app.textViews.firstMatch
        XCTAssertTrue(editor.waitForExistence(timeout: 5))
        editor.typeText("Keyframe layout")
        let done = app.toolbars.buttons.matching(NSPredicate(format: "label IN %@", ["完成", "Done"])).firstMatch
        if done.exists && done.isHittable { done.tap() }
        try tap(app.buttons[tabs + "effects"])

        if phone {
            let choose = control(app.buttons, id: "scene.animation.choose-property", labels: ["动画属性", "Animation properties"])
            try tap(choose)
            try tap(app.buttons.matching(NSPredicate(format: "label IN %@", ["填充色", "Fill color"])).firstMatch)
            let red = field(in: app, component: "R", index: 0)
            let alpha = field(in: app, component: "A", index: 3)
            XCTAssertTrue(red.waitForExistence(timeout: 5))
            XCTAssertTrue(alpha.exists)
            XCTAssertGreaterThanOrEqual(red.frame.width, 60)
            try tap(choose)
            try tap(app.buttons.matching(NSPredicate(format: "label IN %@", ["位置", "Position"])).firstMatch)
        }
        let x = field(in: app, component: "X", index: 0)
        let y = field(in: app, component: "Y", index: 1)
        let add = control(app.buttons, id: "scene.animation.add-key", labels: ["添加关键帧", "Add keyframe"])
        XCTAssertTrue(x.waitForExistence(timeout: 8))
        XCTAssertTrue(y.exists)
        XCTAssertTrue(add.exists)
        try reveal(add, in: app)
        assertToTheRight(add, of: [x, y])
        try tap(add)

        let keyTime = app.buttons.matching(NSPredicate(format: "label MATCHES %@", #"(\d{2}:)?\d{2}:\d{2}\.\d{3}"#)).firstMatch
        XCTAssertTrue(keyTime.waitForExistence(timeout: 5), "New keyframe should appear in the time strip")
        try reveal(keyTime, in: app)
        try tap(keyTime)
        let update = control(app.buttons, id: "scene.animation.update-key", labels: ["更新关键帧", "Update keyframe"])
        XCTAssertTrue(update.waitForExistence(timeout: 5))
        try reveal(update, in: app)
        assertToTheRight(update, of: [x, y])
        let before = x.value as? String
        try tap(x)
        x.typeText("2")
        try reveal(update, in: app)
        try tap(update)
        XCTAssertNotEqual(x.value as? String, before)

        if phone {
            let details = control(app.buttons, id: "scene.animation.key-details", labels: ["插值与时间", "Interpolation and Timing"])
            try reveal(details, in: app)
            try tap(details)
            XCTAssertTrue(app.textFields.matching(NSPredicate(format: "label IN %@ OR placeholderValue IN %@",
                                                              ["目标时间", "Target time"], ["目标时间", "Target time"])).firstMatch
                .waitForExistence(timeout: 3))
            try tap(details)
            let options = control(app.buttons, id: "scene.animation.key-options", labels: ["更多", "More", "关键帧操作", "Keyframe actions"])
            try reveal(options, in: app)
            try tap(options)
        }
        let remove = control(app.buttons, id: "scene.animation.delete-key", labels: ["删除", "Delete", "删除关键帧", "Delete keyframe"])
        try tap(remove)
        XCTAssertTrue(add.waitForExistence(timeout: 5))
        XCTAssertFalse(keyTime.exists)
    }

    private func field(in app: XCUIApplication, component: String, index: Int) -> XCUIElement {
        app.textFields.matching(NSPredicate(format: "identifier == %@ OR label == %@ OR placeholderValue == %@",
                                            "scene.animation.value.\(index)", component, component)).firstMatch
    }

    private func control(_ query: XCUIElementQuery, id: String, labels: [String]) -> XCUIElement {
        let identified = query.matching(identifier: id).firstMatch
        if identified.exists { return identified }
        return query.matching(NSPredicate(format: "label IN %@ AND identifier != %@", labels, "phone.more")).firstMatch
    }

    private func tap(_ element: XCUIElement, file: StaticString = #filePath, line: UInt = #line) throws {
        let target = try XCTUnwrap(element.waitForExistence(timeout: 5) ? element : nil, "Missing \(element)", file: file, line: line)
        target.tap()
    }

    private func reveal(_ element: XCUIElement, in app: XCUIApplication) throws {
        XCTAssertTrue(element.waitForExistence(timeout: 5))
        guard !element.isHittable else { return }
        let scroll = try XCTUnwrap(app.scrollViews.allElementsBoundByIndex
            .filter { $0.frame.width > 150 && $0.frame.height > 90 && $0.frame.minX <= element.frame.midX &&
                      $0.frame.maxX >= element.frame.midX }
            .min { abs($0.frame.midY - element.frame.midY) < abs($1.frame.midY - element.frame.midY) })
        for _ in 0..<4 where !element.isHittable {
            if element.frame.midY > scroll.frame.midY { scroll.swipeUp() } else { scroll.swipeDown() }
        }
        XCTAssertTrue(element.isHittable)
    }

    private func assertToTheRight(_ button: XCUIElement, of fields: [XCUIElement],
                                  file: StaticString = #filePath, line: UInt = #line) {
        let row = fields.map(\.frame).reduce(CGRect.null) { $0.union($1) }
        XCTAssertGreaterThanOrEqual(button.frame.minX, row.maxX - 1, file: file, line: line)
        XCTAssertGreaterThan(min(button.frame.maxY, row.maxY) - max(button.frame.minY, row.minY), 0,
                             file: file, line: line)
    }
}
