import SwiftUI

enum WorkbenchTheme {
    static let canvas = WorkbenchDesign.shared.color("canvas")
    static let panel = WorkbenchDesign.shared.color("panel")
    static let inset = WorkbenchDesign.shared.color("inset")
    static let separator = WorkbenchDesign.shared.color("separator")
    static let defaultAccent = WorkbenchDesign.shared.color("defaultAccent")
    @MainActor static var accent: Color { MobileSettings.shared.accentColor }
    static let secondaryTrack = WorkbenchDesign.shared.color("secondaryTrack")
    static let warning = WorkbenchDesign.shared.color("warning")
    static let timelineSnapFill = WorkbenchDesign.shared.color("timelineSnapFill")
        .opacity(WorkbenchDesign.shared.metric("timelineSnapOpacity"))
    static let timelineSnapBorder = WorkbenchDesign.shared.color("timelineSnapBorder")
}
