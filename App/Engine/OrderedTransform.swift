import Foundation

enum SceneTransformMode: String, Codable, CaseIterable, Identifiable {
    case interpolate = "INTERPOLATE_TO"
    case multiply = "MULTIPLY_BY"

    var id: Self { self }
}

struct SceneTransformOperation: Decodable, Identifiable {
    let id: String
    let start: MediaTimestamp
    let end: MediaTimestamp
    let values: [Double]
    let componentMask: Int
    let mode: SceneTransformMode
    let acceleration: Double
    let curve: SceneCurve?
}

struct SceneTransformCommand: Encodable {
    let kind: String
    let layerId: String
    let directory: String?
    let property: String
    let nodeId: String?
    let rangeId: String?
    let state: String
    let operationId: String
    var index: Int?
    var start: MediaTimestamp?
    var end: MediaTimestamp?
    var values: [Double]?
    var componentMask: Int?
    var mode: SceneTransformMode?
    var acceleration: Double?
    var curve: SceneCurve?
    var clearCurve: Bool?

    init(kind: String, layerID: String, directory: String? = nil, target: SceneProperty, operationID: String) {
        self.kind = kind
        layerId = layerID
        self.directory = directory
        property = target.property
        nodeId = target.nodeId
        rangeId = target.rangeId
        state = target.state
        operationId = operationID
    }
}

enum SceneTransformTime {
    static func display(_ time: MediaTimestamp) -> String {
        let (milliseconds, overflow) = time.numerator.multipliedReportingOverflow(by: 1_000)
        guard !overflow, milliseconds != .min, time.denominator > 0, milliseconds % time.denominator == 0 else {
            return "\(time.numerator)/\(time.denominator)"
        }
        let magnitude = abs(milliseconds / time.denominator)
        let sign = time.numerator < 0 ? "-" : ""
        let hours = magnitude / 3_600_000
        let minutes = magnitude / 60_000 % 60
        let seconds = magnitude / 1_000 % 60
        let fraction = magnitude % 1_000
        return hours > 0 ? sign + String(format: "%02lld:%02lld:%02lld.%03lld", hours, minutes, seconds, fraction)
                         : sign + String(format: "%02lld:%02lld.%03lld", minutes, seconds, fraction)
    }

    static func parse(_ text: String) -> MediaTimestamp? {
        let value = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let ratio = value.split(separator: "/", omittingEmptySubsequences: false)
        if ratio.count == 2, let numerator = Int64(ratio[0]), let denominator = Int64(ratio[1]), denominator > 0 {
            return MediaTimestamp(numerator: numerator, denominator: denominator)
        }
        let sign: Int64 = value.hasPrefix("-") ? -1 : 1
        let digits = value.first == "+" || value.first == "-" ? value.dropFirst() : value[...]
        let parts = digits.split(separator: ":", omittingEmptySubsequences: false)
        guard (1...3).contains(parts.count), let last = parts.last else { return nil }
        var whole: Int64 = 0
        for part in parts.dropLast() {
            guard let number = unsigned(part), let total = scaling(whole, by: 60, adding: number) else { return nil }
            whole = total
        }
        let decimal = last.split(separator: ".", omittingEmptySubsequences: false)
        guard (1...2).contains(decimal.count), let wholeSeconds = unsigned(decimal[0]),
              let seconds = scaling(whole, by: 60, adding: wholeSeconds) else { return nil }
        if decimal.count == 1 {
            return MediaTimestamp(numerator: sign * seconds, denominator: 1)
        }
        guard decimal[1].count <= 18, let fraction = unsigned(decimal[1]),
              let denominator = Int64("1" + String(repeating: "0", count: decimal[1].count)),
              let numerator = scaling(seconds, by: denominator, adding: fraction) else { return nil }
        return MediaTimestamp(numerator: sign * numerator, denominator: denominator)
    }

    private static func unsigned(_ text: Substring) -> Int64? {
        guard !text.isEmpty, text.allSatisfy({ ("0"..."9").contains($0) }) else { return nil }
        return Int64(text)
    }

    private static func scaling(_ base: Int64, by factor: Int64, adding suffix: Int64) -> Int64? {
        let (scaled, scaleOverflow) = base.multipliedReportingOverflow(by: factor)
        let (sum, sumOverflow) = scaled.addingReportingOverflow(suffix)
        return scaleOverflow || sumOverflow ? nil : sum
    }
}
