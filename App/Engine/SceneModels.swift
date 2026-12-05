import CoreGraphics
import Foundation

struct SceneTimelineTrack: Decodable, Identifiable {
    let id: String
    let name: String
    let clips: [SceneTimelineClip]
}

struct SceneTimelineClip: Decodable, Identifiable {
    let id: String
    let trackId: String
    let subtitleId: String?
    let name: String
    let kind: String
    let start: MediaTimestamp
    let end: MediaTimestamp
    let animationOffset: MediaTimestamp
    let effects: [SubtitleEffect]?
    let keyframes: [SceneTimelineMarker]
}

struct SceneTimelineMarker: Decodable, Hashable {
    let time: MediaTimestamp
    let property: String
    let state: String
    let nodeId: String?
    let rangeId: String?
}

enum SceneCanvasTool: String, Equatable {
    case inactive, select, editMask, rectangleMask, vectorMask, addContour, addHole
}

struct ScenePointValue: Codable, Equatable {
    let x: Double
    let y: Double

    init(x: Double, y: Double) {
        self.x = x
        self.y = y
    }

    init(_ point: CGPoint) { self.init(x: point.x, y: point.y) }
    var point: CGPoint { CGPoint(x: x, y: y) }
}

struct SceneCommand: Encodable {
    var kind: String
    var directory: String?
    var projectDirectory: String?
    var layerId: String?
    var trackId: String?
    var subtitleId: String?
    var nodeId: String?
    var contourId: String?
    var rangeId: String?
    var state: String?
    var property: String?
    var time: MediaTimestamp?
    var newTime: MediaTimestamp?
    var start: MediaTimestamp?
    var end: MediaTimestamp?
    var values: [Double]?
    var curves: [SceneCurve]?
    var shape: String?
    var name: String?
    var width: Double?
    var height: Double?
    var cornerRadius: Double?
    var inverted: Bool?
    var append: Bool?
    var hole: Bool?
    var point: ScenePointValue?
    var points: [ScenePointValue]?
    var startIndex: Int?
    var length: Int?
    var row: SceneEffectRow?
    var before: SceneEffectRow?
    var corner: Int?
    var absolute: Bool?
}

struct SceneDetails: Decodable {
    let layerId: String
    let properties: [SceneProperty]
    let ranges: [SceneTextRange]
    let effectRows: [SceneEffectRow]
    let shape: SceneShape?
    let mask: SceneMask?
}

struct SceneGeometry: Decodable {
    let hitLayerId: String?
    let outline: [ScenePointValue]
    let parentMatrix: [Double]?
    let snapFrame: [ScenePointValue]?
    let mask: SceneMask?
}

struct SceneProperty: Decodable, Identifiable {
    let property: String
    let nodeId: String?
    let rangeId: String?
    let state: String
    let baseValues: [Double]
    let values: [Double]
    let ordered: Bool
    let keys: [SceneKeyframe]
    let colorSpace: String?
    let operations: [SceneTransformOperation]?

    var id: String { [property, nodeId ?? "", rangeId ?? "", state].joined(separator: ":") }
    var isMask: Bool { property.hasPrefix("MASK_") }
}

struct SceneEffectRow: Codable, Identifiable, Equatable {
    let instanceId: String?
    let name: String?
    let property: String?
    let nodeId: String?
    let rangeId: String?
    let state: String?

    var id: String { instanceId ?? [property ?? "", nodeId ?? "", rangeId ?? "", state ?? ""].joined(separator: ":") }
}

struct SceneTextRange: Decodable, Identifiable {
    let id: String
    let text: String
    let start: Int
    let length: Int
}

struct SceneKeyframe: Decodable, Identifiable {
    let time: MediaTimestamp
    let values: [Double]
    let curves: [SceneCurve]

    var id: MediaTimestamp { time }
}

enum SceneInterpolation: String, Codable, CaseIterable, Identifiable {
    case hold = "HOLD", linear = "LINEAR", easeIn = "EASE_IN", easeOut = "EASE_OUT"
    case easeInOut = "EASE_IN_OUT", power = "POWER"

    var id: Self { self }
    var title: String {
        switch self {
        case .hold: "保持"
        case .linear: "线性"
        case .easeIn: "缓入"
        case .easeOut: "缓出"
        case .easeInOut: "缓入缓出"
        case .power: "幂曲线"
        }
    }
}

struct SceneCurve: Codable, Equatable {
    var interpolation: SceneInterpolation = .linear
    var exponent = 1.0
    var start = 0.0
    var end = 1.0
    var reverse = false
}

struct SceneShape: Decodable {
    let kind: String
    let width: Double
    let height: Double
    let cornerRadius: Double
}

struct SceneMask: Decodable {
    let anchor: ScenePointValue
    let pivot: ScenePointValue
    let offset: ScenePointValue
    let referenceOrigin: ScenePointValue
    let referenceSize: ScenePointValue
    let kind: String
    let inverted: Bool
    let topologyLocked: Bool
    var matrix: [Double]
    var topLeft: ScenePointValue?
    var bottomRight: ScenePointValue?
    var contours: [SceneMaskContour]
}

struct SceneMaskContour: Decodable, Identifiable {
    let id: String
    var nodes: [SceneMaskNode]
}

struct SceneMaskNode: Decodable, Identifiable {
    let id: String
    var position: ScenePointValue
    var inHandle: ScenePointValue
    var outHandle: ScenePointValue
}
