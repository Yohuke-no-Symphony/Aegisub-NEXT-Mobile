import Foundation

struct MobileWorkspacePreferences: Codable {
    let version: Int
    var values: [String: SettingsJSON]

    init(values: [String: SettingsJSON] = [:]) {
        self.version = 1
        self.values = values
    }

    static func controls(_ path: String) -> Bool {
        switch path {
        case "TimelineClassicTimingEnabled", "TimelineSnapEnabled", "TimelineStepEnabled",
             "TimelineAutoSeekEnabled", "TimelineSpectrumVisible", "TimelineWaveformVisible",
             "TimelineAudioSnapEnabled", "Koumori.SnapEnabled", "MaskSnapEnabled",
             "SubtitleListHideTimes", "SubtitleListHideDuration",
             "StylePanelSection", "EffectPanelSection":
            true
        default:
            false
        }
    }
}
