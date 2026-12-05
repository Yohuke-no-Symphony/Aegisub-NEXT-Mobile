import Foundation

struct MobileAudioAnalysisRecipe: Codable, Equatable, Sendable {
    enum Window: Int, Codable, CaseIterable, Identifiable, Sendable {
        case hann, hamming, blackman
        var id: Self { self }
        var title: String {
            switch self {
            case .hann: "Hann"
            case .hamming: "Hamming"
            case .blackman: "Blackman"
            }
        }
    }

    var spectrumSampleRate = 16_000
    var fftSize = 1_024
    var hopDivisor = 4
    var frequencyBins = 128
    var waveformBaseSamples = 512
    var minimumFrequency = 40.0
    var maximumFrequency = 8_000.0
    var minimumDecibels = -80.0
    var maximumDecibels = 0.0
    var window = Window.hann

    private enum CodingKeys: String, CodingKey {
        case spectrumSampleRate = "SpectrumSampleRate"
        case fftSize = "FftSize"
        case hopDivisor = "HopDivisor"
        case frequencyBins = "FrequencyBins"
        case waveformBaseSamples = "WaveformBaseSamples"
        case minimumFrequency = "MinimumFrequency"
        case maximumFrequency = "MaximumFrequency"
        case minimumDecibels = "MinimumDecibels"
        case maximumDecibels = "MaximumDecibels"
        case window = "Window"
    }
}

extension MobileSettings {
    var audioAnalysisRecipe: MobileAudioAnalysisRecipe {
        get {
            guard let raw = value("AudioAnalysis.Recipe"), let data = try? JSONEncoder().encode(raw) else { return .init() }
            return (try? JSONDecoder().decode(MobileAudioAnalysisRecipe.self, from: data)) ?? .init()
        }
        set {
            guard let data = try? JSONEncoder().encode(newValue),
                  let raw = try? JSONDecoder().decode(SettingsJSON.self, from: data) else { return }
            set("AudioAnalysis.Recipe", raw)
        }
    }
}
