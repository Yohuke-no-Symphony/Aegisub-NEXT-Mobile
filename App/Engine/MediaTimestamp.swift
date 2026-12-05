import Foundation

struct MediaTimestamp: Codable, Hashable {
    let numerator: Int64
    let denominator: Int64

    init(numerator: Int64, denominator: Int64) {
        self.numerator = numerator
        self.denominator = denominator
    }

    init(seconds: Double) {
        let scale: Int64 = 1_000_000
        let maximum = Double(Int64.max / 2) / Double(scale)
        let safe = seconds.isFinite ? min(maximum, max(-maximum, seconds)) : 0
        numerator = Int64((safe * Double(scale)).rounded())
        denominator = scale
    }

    var seconds: Double {
        guard denominator != 0 else { return 0 }
        return Double(numerator) / Double(denominator)
    }

    func precedes(_ other: Self) -> Bool {
        Int128(numerator) * Int128(other.denominator) < Int128(other.numerator) * Int128(denominator)
    }

    var display: String {
        let milliseconds = Int64(max(0, (seconds * 1_000).rounded()))
        let hours = milliseconds / 3_600_000
        let minutes = milliseconds / 60_000 % 60
        let remaining = milliseconds / 1_000 % 60
        let fraction = milliseconds % 1_000
        if hours > 0 {
            return String(format: "%02lld:%02lld:%02lld.%03lld", hours, minutes, remaining, fraction)
        }
        return String(format: "%02lld:%02lld.%03lld", minutes, remaining, fraction)
    }

    static func parse(_ value: String) -> MediaTimestamp? {
        let parts = value.trimmingCharacters(in: .whitespacesAndNewlines).split(separator: ":", omittingEmptySubsequences: false)
        guard (1...3).contains(parts.count) else { return nil }
        var amount = 0.0
        for part in parts {
            guard let number = Double(part), number.isFinite, number >= 0 else { return nil }
            amount = amount * 60 + number
        }
        return MediaTimestamp(seconds: amount)
    }
}
