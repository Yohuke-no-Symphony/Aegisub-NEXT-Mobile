import Accelerate
import AVFoundation
import Foundation

struct TimelineAudioAccumulator {
    private(set) var sampleCount = 0
    private let recipe: MobileAudioAnalysisRecipe
    private let transform: TimelineSpectrumTransform
    private let filter: [Float]
    private let decimation: Int
    private let hopSize: Int
    private let peakBucket: Int
    private let spectrumReduction: Int
    private var pendingSpectrumColumns = 0
    private var currentColumn: [UInt8]
    private var combinedColumn: [UInt8]
    private var peakMinimum: Float = .infinity
    private var peakMaximum: Float = -.infinity
    private var peaks: [TimelineAudioPeak] = []
    private var spectrum = Data()
    private var raw = [Float](repeating: 0, count: 31)
    private var decimated: [Float]
    private var nextWindow = 0

    init(recipe: MobileAudioAnalysisRecipe = .init(), durationHint: Double = 0) throws {
        guard [8_000, 16_000, 24_000, 48_000].contains(recipe.spectrumSampleRate),
              [512, 1024, 2048, 4096].contains(recipe.fftSize),
              [2, 4, 8].contains(recipe.hopDivisor),
              [64, 128, 256, 512].contains(recipe.frequencyBins),
              [128, 256, 512, 1024, 2048].contains(recipe.waveformBaseSamples),
              recipe.minimumFrequency >= 10,
              recipe.maximumFrequency <= Double(recipe.spectrumSampleRate) / 2,
              (-160 ... -10).contains(recipe.minimumDecibels),
              (-40 ... 20).contains(recipe.maximumDecibels),
              (10 ... 160).contains(recipe.maximumDecibels - recipe.minimumDecibels) else {
            throw MediaError.unableToRead
        }
        self.recipe = recipe
        transform = try TimelineSpectrumTransform(recipe: recipe)
        filter = TimelineSpectrumTransform.decimationFilter(spectrumRate: recipe.spectrumSampleRate)
        decimation = TimelineAudioAnalysis.sampleRate / recipe.spectrumSampleRate
        hopSize = recipe.fftSize / recipe.hopDivisor
        let waveformBytes = durationHint * Double(TimelineAudioAnalysis.sampleRate) /
            Double(recipe.waveformBaseSamples) * Double(MemoryLayout<TimelineAudioPeak>.stride)
        let spectrumBytes = durationHint * Double(recipe.spectrumSampleRate) / Double(hopSize) * Double(recipe.frequencyBins)
        peakBucket = recipe.waveformBaseSamples * Self.reduction(bytes: waveformBytes, budget: 8 * 1024 * 1024)
        spectrumReduction = Self.reduction(bytes: spectrumBytes, budget: 16 * 1024 * 1024)
        currentColumn = [UInt8](repeating: 0, count: recipe.frequencyBins)
        combinedColumn = currentColumn
        decimated = [Float](repeating: 0, count: recipe.fftSize / 2)
    }

    mutating func align(to sample: Int) throws {
        while sampleCount < sample {
            try Task.checkCancellation()
            let count = min(8_192, sample - sampleCount)
            append(ArraySlice(repeating: 0, count: count))
        }
    }

    mutating func append(_ pcm: ArraySlice<Float>) {
        for value in pcm {
            let finite = value.isFinite ? value : 0
            peakMinimum = min(peakMinimum, finite)
            peakMaximum = max(peakMaximum, finite)
            sampleCount += 1
            if sampleCount.isMultiple(of: peakBucket) {
                appendPeak()
            }
        }
        raw.append(contentsOf: pcm)
        processSpectrum()
    }

    mutating func finish(duration: Double, url: URL? = nil, trackID: CMPersistentTrackID? = nil) -> TimelineAudioAnalysis {
        if !sampleCount.isMultiple(of: peakBucket) {
            appendPeak()
        }
        if sampleCount > 0 {
            raw.append(contentsOf: repeatElement(0, count: 31 + recipe.fftSize / 2 * decimation))
            processSpectrum()
        }
        if pendingSpectrumColumns > 0 {
            spectrum.append(contentsOf: combinedColumn)
        }
        let columns = Int(ceil(duration * Double(recipe.spectrumSampleRate) / Double(hopSize * spectrumReduction)))
        let byteCount = columns * recipe.frequencyBins
        if spectrum.count > byteCount {
            spectrum.removeSubrange(byteCount..<spectrum.count)
        }
        return TimelineAudioAnalysis(duration: duration, peaks: peaks, spectrum: spectrum,
                                     recipe: recipe, peakBucket: peakBucket, spectrumReduction: spectrumReduction,
                                     sourceURL: url, trackID: trackID)
    }

    private mutating func appendPeak() {
        peaks.append(TimelineAudioPeak(minimum: peakMinimum, maximum: peakMaximum))
        peakMinimum = .infinity
        peakMaximum = -.infinity
    }

    private mutating func processSpectrum() {
        guard raw.count >= filter.count else { return }
        let count = (raw.count - filter.count) / decimation + 1
        var converted = [Float](repeating: 0, count: count)
        vDSP_desamp(raw, vDSP_Stride(decimation), filter, &converted, vDSP_Length(count), vDSP_Length(filter.count))
        raw.removeFirst(count * decimation)
        decimated.append(contentsOf: converted)
        while nextWindow + recipe.fftSize <= decimated.count {
            transform.readColumn(samples: decimated, start: nextWindow, into: &currentColumn)
            appendSpectrumColumn()
            nextWindow += hopSize
        }
        if nextWindow > 0 {
            decimated.removeFirst(nextWindow)
            nextWindow = 0
        }
    }

    private mutating func appendSpectrumColumn() {
        if spectrumReduction == 1 {
            spectrum.append(contentsOf: currentColumn)
            return
        }
        for row in currentColumn.indices {
            combinedColumn[row] = pendingSpectrumColumns == 0 ? currentColumn[row] :
                max(currentColumn[row], combinedColumn[row])
        }
        pendingSpectrumColumns += 1
        if pendingSpectrumColumns == spectrumReduction {
            spectrum.append(contentsOf: combinedColumn)
            pendingSpectrumColumns = 0
        }
    }

    private static func reduction(bytes: Double, budget: Double) -> Int {
        guard bytes > budget else { return 1 }
        return 1 << Int(ceil(log2(bytes / budget)))
    }
}
