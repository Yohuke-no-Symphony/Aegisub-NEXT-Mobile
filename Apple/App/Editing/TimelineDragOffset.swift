import Foundation

enum TimelineDragOffset {
    static func format(seconds: Double) -> String? {
        guard let milliseconds = Int64(exactly: (seconds * 1000).rounded()) else { return nil }
        if milliseconds == 0 { return "0ms" }
        let sign = milliseconds < 0 ? "-" : "+"
        let value = milliseconds.magnitude
        if value < 1_000 { return "\(sign)\(value)ms" }
        let fraction = pad(value % 1000, to: 3)
        let seconds = value / 1000
        if seconds < 60 { return "\(sign)\(seconds).\(fraction)s" }
        let tail = "\(pad(seconds % 60, to: 2)).\(fraction)"
        let minutes = seconds / 60
        if minutes < 60 { return "\(sign)\(minutes):\(tail)" }
        return "\(sign)\(minutes / 60):\(pad(minutes % 60, to: 2)):\(tail)"
    }

    private static func pad(_ value: UInt64, to digits: Int) -> String {
        let text = String(value)
        return String(repeating: "0", count: max(0, digits - text.count)) + text
    }
}
