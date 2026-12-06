import Foundation

enum TimelineAudioTrack: CaseIterable {
    case spectrogram, waveform

    var accessibilityID: String {
        switch self {
        case .spectrogram: "timeline.audio.spectrogram"
        case .waveform: "timeline.audio.waveform"
        }
    }

    var heightPreferenceKey: String { accessibilityID + ".height" }

    func title(locale: Locale) -> String {
        switch self {
        case .spectrogram: String(localized: "语谱", locale: locale)
        case .waveform: String(localized: "波形", locale: locale)
        }
    }
}

struct TimelineAudioTrackHeights: Equatable {
    static let range = 32...240
    var spectrogram = 68
    var waveform = 44

    subscript(track: TimelineAudioTrack) -> Int {
        get {
            switch track {
            case .spectrogram: spectrogram
            case .waveform: waveform
            }
        }
        set {
            let height = min(Self.range.upperBound, max(Self.range.lowerBound, newValue))
            switch track {
            case .spectrogram: spectrogram = height
            case .waveform: waveform = height
            }
        }
    }
}
