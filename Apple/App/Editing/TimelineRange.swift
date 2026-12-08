import Foundation

struct TimelineRange: Equatable {
    let start: Double
    let end: Double

    init?(_ first: Double, _ second: Double) {
        guard first.isFinite, second.isFinite, first != second else { return nil }
        start = min(first, second)
        end = max(first, second)
    }

    func mediaRange(offset: Double, duration: Double) -> Range<Double>? {
        let lower = max(0, start + offset)
        let upper = min(duration, end + offset)
        return lower < upper ? lower..<upper : nil
    }
}
