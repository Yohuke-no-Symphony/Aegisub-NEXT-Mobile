import Foundation

struct TimelineAudioDetail: Sendable {
    let startSample: Int
    let samples: [Float]
    let spectrum: TimelineAudioAnalysis?

    var covers: Range<Int> { startSample..<(startSample + samples.count) }

    func peak(from start: Double, to end: Double) -> TimelineAudioPeak? {
        let sampleRate = Double(TimelineAudioAnalysis.sampleRate)
        let first = Int(floor(start * sampleRate))
        let last = max(first + 1, Int(ceil(end * sampleRate)))
        guard first >= covers.lowerBound, last <= covers.upperBound else { return nil }
        let slice = samples[(first - startSample)..<(last - startSample)]
        guard let lowest = slice.min(), let highest = slice.max() else { return nil }
        return TimelineAudioPeak(minimum: lowest, maximum: highest)
    }
}
