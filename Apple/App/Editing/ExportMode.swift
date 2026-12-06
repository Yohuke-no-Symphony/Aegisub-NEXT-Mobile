import SwiftUI

enum ExportMode: String, CaseIterable, Identifiable {
    case subtitles, video

    var id: Self { self }
    var title: LocalizedStringKey {
        self == .subtitles ? "字幕" : "视频压制"
    }
}
