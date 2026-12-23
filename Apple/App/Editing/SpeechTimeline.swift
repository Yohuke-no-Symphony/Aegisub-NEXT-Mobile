import Foundation

struct SpeechTimelineItem {
    let id: UUID
    let start: Double
    let end: Double
    let speaker: SpeechIdentity
    let lane: Int
}

/// A snapshot is rebuilt only when candidates, times or role filters change, never on a playback tick.
final class SpeechTimeline {
    let rows: [SpeechTimelineItem]
    let laneCount: Int
    private let runningEnds: [Double]

    @MainActor
    init?(_ candidates: [SpeechCandidate]) {
        var items: [SpeechTimelineItem] = []
        var ends: [Double] = []
        var occupied: [Double] = []
        let sorted = candidates.compactMap { candidate -> (UUID, SpeechIdentity, Double, Double)? in
            guard let speaker = candidate.speaker, let interval = candidate.interval else { return nil }
            return (candidate.id, speaker, interval.start.seconds, interval.end.seconds)
        }.sorted { $0.2 < $1.2 }
        for (id, role, start, end) in sorted {
            let lane = occupied.firstIndex(where: { $0 <= start }) ?? occupied.count
            if lane == occupied.count { occupied.append(end) } else { occupied[lane] = end }
            items.append(SpeechTimelineItem(id: id, start: start, end: end, speaker: role, lane: lane))
            ends.append(max(ends.last ?? end, end))
        }
        guard !items.isEmpty else { return nil }
        rows = items
        laneCount = occupied.count
        runningEnds = ends
    }

    func visible(from start: Double, to end: Double) -> [SpeechTimelineItem] {
        var first = 0
        var last = rows.count
        while first < last {
            let middle = (first + last) / 2
            if runningEnds[middle] <= start { first = middle + 1 } else { last = middle }
        }
        // A long turn can overlap shorter turns which have already finished.
        return rows[first...].prefix { $0.start < end }.filter { $0.end > start }
    }
}
