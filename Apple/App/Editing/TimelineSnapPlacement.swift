struct TimelineSnapPlacement {
    let anchor: MediaTimestamp
    let isSnapped: Bool
    var anchorsEnd = false

    var target: Double? { isSnapped ? anchor.seconds : nil }

    func clamped(minimum: Double = 0, maximum: Double = .greatestFiniteMagnitude,
                 preserving limits: [MediaTimestamp] = []) -> Self {
        let limited = min(maximum, max(minimum, anchor.seconds))
        guard abs(limited - anchor.seconds) > 2 * max(limited.ulp, anchor.seconds.ulp) else { return self }
        return Self(anchor: limits.first { $0.seconds == limited } ?? MediaTimestamp(seconds: limited), isSnapped: false)
    }

    static func trim(at time: Double, boundary: MediaTimestamp?, startEdge: Bool,
                     placement: @autoclosure () -> Self) -> Self {
        guard let boundary else { return placement() }
        if startEdge ? time <= boundary.seconds : time >= boundary.seconds {
            return Self(anchor: boundary, isSnapped: false)
        }
        let candidate = placement()
        if startEdge ? candidate.anchor.precedes(boundary) : boundary.precedes(candidate.anchor) {
            return Self(anchor: boundary, isSnapped: false)
        }
        return candidate
    }

    static func move(start: Double, length: Double, startTarget: MediaTimestamp?, endTarget: MediaTimestamp?,
                     fallback: @autoclosure () -> Double) -> Self {
        if let endTarget {
            let alignedStart = endTarget.seconds - length
            if startTarget.map({ abs(alignedStart - start) < abs($0.seconds - start) }) ?? true {
                return alignedStart < -2 * max(endTarget.seconds.ulp, length.ulp)
                    ? Self(anchor: MediaTimestamp(seconds: 0), isSnapped: false)
                    : Self(anchor: endTarget, isSnapped: true, anchorsEnd: true)
            }
        }
        return Self(anchor: startTarget ?? MediaTimestamp(seconds: fallback()), isSnapped: startTarget != nil).clamped()
    }
}
