import Foundation

enum EngineScalar: Codable, Hashable {
    case number(Double)
    case boolean(Bool)
    case text(String)
    case time(MediaTimestamp)
    case vector(Double, Double, Double?)
    case null

    init(from decoder: Decoder) throws {
        let input = try decoder.singleValueContainer()
        if input.decodeNil() {
            self = .null
        } else if let value = try? input.decode(Bool.self) {
            self = .boolean(value)
        } else if let value = try? input.decode(Double.self) {
            self = .number(value)
        } else if let value = try? input.decode(String.self) {
            self = .text(value)
        } else if let value = try? input.decode(EffectVector.self) {
            self = .vector(value.x, value.y, value.z)
        } else {
            self = .time(try input.decode(MediaTimestamp.self))
        }
    }

    func encode(to encoder: Encoder) throws {
        var result = encoder.singleValueContainer()
        switch self {
        case .number(let value): try result.encode(value)
        case .boolean(let value): try result.encode(value)
        case .text(let value): try result.encode(value)
        case .time(let value): try result.encode(value)
        case .vector(let x, let y, let z): try result.encode(EffectVector(x: x, y: y, z: z))
        case .null: try result.encodeNil()
        }
    }

    var display: String {
        switch self {
        case .boolean(let value): value ? "true" : "false"
        case .number(let value): String(format: "%g", value)
        case .text(let value): value
        case .time(let value): value.display
        case .vector(let x, let y, let z): [x, y, z].compactMap { $0 }.map { String(format: "%g", $0) }.joined(separator: ", ")
        case .null: ""
        }
    }

    func replacingValue(with text: String) -> Self? {
        switch self {
        case .boolean: Bool(text.lowercased()).map(Self.boolean)
        case .number: Double(text).flatMap { $0.isFinite ? .number($0) : nil }
        case .text, .null: .text(text)
        case .time: MediaTimestamp.parse(text).map(Self.time)
        case .vector(_, _, let z):
            Self.parseVector(text, requiresZ: z != nil)
        }
    }

    private static func parseVector(_ text: String, requiresZ: Bool) -> Self? {
        let fields = text.split(separator: ",", omittingEmptySubsequences: false)
        let values = fields.compactMap { Double($0.trimmingCharacters(in: .whitespaces)) }
        guard fields.count == (requiresZ ? 3 : 2), values.count == fields.count,
              values.allSatisfy(\.isFinite) else { return nil }
        return .vector(values[0], values[1], requiresZ ? values[2] : nil)
    }
}
