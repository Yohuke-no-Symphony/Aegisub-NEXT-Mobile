import Foundation

enum SettingsJSON: Codable, Equatable, Sendable {
    case object([String: SettingsJSON])
    case array([SettingsJSON])
    case string(String)
    case number(Double)
    case bool(Bool)
    case null

    init(from decoder: any Decoder) throws {
        let container = try decoder.singleValueContainer()
        if container.decodeNil() { self = .null }
        else if let value = try? container.decode(Bool.self) { self = .bool(value) }
        else if let value = try? container.decode(Double.self) { self = .number(value) }
        else if let value = try? container.decode(String.self) { self = .string(value) }
        else if let value = try? container.decode([SettingsJSON].self) { self = .array(value) }
        else { self = .object(try container.decode([String: SettingsJSON].self)) }
    }

    func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        switch self {
        case .object(let value): try container.encode(value)
        case .array(let value): try container.encode(value)
        case .string(let value): try container.encode(value)
        case .number(let value): try container.encode(value)
        case .bool(let value): try container.encode(value)
        case .null: try container.encodeNil()
        }
    }

    subscript(_ name: String) -> SettingsJSON? {
        guard case .object(let dictionary) = self else { return nil }
        return dictionary[name]
    }

    var elements: [SettingsJSON] {
        guard case .array(let elements) = self else { return [] }
        return elements
    }

    var text: String? {
        guard case .string(let value) = self else { return nil }
        return value
    }

    var numeric: Double? {
        guard case .number(let value) = self, value.isFinite else { return nil }
        return value
    }

    var integer: Int? { numeric.flatMap { Int(exactly: $0) } }

    var boolean: Bool? {
        guard case .bool(let value) = self else { return nil }
        return value
    }

    func replacing(_ keys: ArraySlice<String>, with value: Self) -> Self {
        guard let key = keys.first else { return value }
        var properties: [String: Self] = [:]
        if case .object(let dictionary) = self { properties = dictionary }
        properties[key] = (properties[key] ?? .object([:])).replacing(keys.dropFirst(), with: value)
        return .object(properties)
    }
}
