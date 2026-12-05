import AVFoundation
import Foundation

struct TimelineAudioPeak: Equatable, Sendable {
    let minimum: Float
    let maximum: Float

    static let silence = Self(minimum: 0, maximum: 0)

    func merged(with other: Self) -> Self {
        Self(minimum: min(minimum, other.minimum), maximum: max(maximum, other.maximum))
    }
}

struct TimelineAudioAnalysis: Sendable, Identifiable {
    let id: UUID = UUID()
    static let sampleRate = 48_000
    let frequencyRows: Int
    let peakSeconds: Double
    let columnSeconds: Double
    let finestColumnSeconds: Double
    let recipe: MobileAudioAnalysisRecipe

    private let waveLevels: [[TimelineAudioPeak]]
    private let spectrumLevels: [Data]
    let duration: Double
    let sourceURL: URL?
    let trackID: CMPersistentTrackID?

    init(duration: Double, peaks: [TimelineAudioPeak], spectrum: Data, recipe: MobileAudioAnalysisRecipe,
         peakBucket: Int, spectrumReduction: Int, sourceURL: URL? = nil, trackID: CMPersistentTrackID? = nil) {
        self.recipe = recipe
        frequencyRows = recipe.frequencyBins
        peakSeconds = Double(peakBucket) / Double(Self.sampleRate)
        finestColumnSeconds = Double(recipe.fftSize / recipe.hopDivisor) / Double(recipe.spectrumSampleRate)
        columnSeconds = finestColumnSeconds * Double(spectrumReduction)
        self.duration = duration
        self.sourceURL = sourceURL
        self.trackID = trackID
        var waves = [peaks]
        while let previous = waves.last, previous.count > 1 {
            waves.append(stride(from: 0, to: previous.count, by: 2).map { index in
                index + 1 < previous.count ? previous[index].merged(with: previous[index + 1]) : previous[index]
            })
        }
        waveLevels = waves

        var spectra = [spectrum]
        let rows = frequencyRows
        while let previous = spectra.last, previous.count > rows {
            let oldColumns = previous.count / rows
            let nextColumns = (oldColumns + 1) / 2
            var next = Data(count: nextColumns * rows)
            previous.withUnsafeBytes { source in
                next.withUnsafeMutableBytes { destination in
                    let input = source.bindMemory(to: UInt8.self)
                    let output = destination.bindMemory(to: UInt8.self)
                    for column in 0..<nextColumns {
                        let left = column * 2 * rows
                        let right = min(column * 2 + 1, oldColumns - 1) * rows
                        for row in 0..<rows {
                            output[column * rows + row] = max(input[left + row], input[right + row])
                        }
                    }
                }
            }
            spectra.append(next)
        }
        spectrumLevels = spectra
    }

    func peak(from start: Double, to end: Double) -> TimelineAudioPeak? {
        guard end > 0, start < duration, start < end else { return nil }
        let level = preferredLevel(interval: end - start, base: peakSeconds, count: waveLevels.count)
        let stride = peakSeconds * Double(1 << level)
        let peaks = waveLevels[level]
        guard !peaks.isEmpty else { return nil }
        let first = min(peaks.count - 1, max(0, Int(floor(start / stride))))
        let last = min(peaks.count, max(first + 1, Int(ceil(end / stride))))
        return peaks[(first + 1)..<last].reduce(peaks[first]) { $0.merged(with: $1) }
    }

    func energyBoundary(around time: Double, tolerance: Double) -> Double? {
        let peaks = waveLevels[0]
        guard peaks.count > 1, tolerance >= peakSeconds / 2 else { return nil }
        let first = min(peaks.count, max(1, Int(ceil((time - tolerance) / peakSeconds))))
        let last = min(peaks.count, max(1, Int(floor((time + tolerance) / peakSeconds)) + 1))
        guard first < last else { return nil }
        let threshold: Float = 0.035
        func amplitude(_ index: Int) -> Float {
            let sample = peaks[index]
            return max(abs(sample.minimum), abs(sample.maximum))
        }
        let candidates = (first..<last).filter { index in
            let previous = amplitude(index - 1)
            let current = amplitude(index)
            return (previous < threshold) != (current < threshold) && abs(previous - current) >= threshold / 2
        }
        return candidates.map { Double($0) * peakSeconds }.min { abs($0 - time) < abs($1 - time) }
    }

    func spectrumColumns(for pixelDuration: Double) -> (data: Data, seconds: Double) {
        let level = preferredLevel(interval: pixelDuration, base: columnSeconds, count: spectrumLevels.count)
        return (spectrumLevels[level], columnSeconds * Double(1 << level))
    }

    private func preferredLevel(interval: Double, base: Double, count: Int) -> Int {
        guard interval > base else { return 0 }
        return min(count - 1, Int(log2(interval / base)))
    }
}
