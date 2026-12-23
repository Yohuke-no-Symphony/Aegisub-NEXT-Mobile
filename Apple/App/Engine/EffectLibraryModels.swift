import Foundation
import UniformTypeIdentifiers

enum EffectLibraryFileType {
    static let library = UTType(importedAs: "com.yosymph.aeginext.library", conformingTo: .zip)
    static let voice = UTType(importedAs: "com.yosymph.aeginext.voice", conformingTo: .zip)
    static let exports = UTType(importedAs: "com.yosymph.aeginext.exports", conformingTo: .json)
    static let effect = UTType(importedAs: "com.yosymph.aeginext.effect", conformingTo: .json)
    static let script = UTType(importedAs: "com.yosymph.aeginext.script", conformingTo: .plainText)
    static let importTypes = [library, voice, exports, WorkbenchDocument.styleType, effect, script, WorkbenchDocument.assType]

    static func maximumBytes(for url: URL) -> Int? {
        switch url.pathExtension.lowercased() {
        case "aegilibrary", "aegivoice", "aegistyles": 1_024 * 1_024 * 1_024
        case "aegiexports": 4 * 1_024 * 1_024
        case "ass": 16 * 1_024 * 1_024
        case "aegieffect": 8 * 1_024 * 1_024
        case "aegifx": 1_024 * 1_024
        default: nil
        }
    }
}

struct EffectLibraryState: Decodable, Sendable {
    let revision: String
    let stylePresets: [SubtitleStylePreset]
    let effectPresets: [SubtitleEffectPreset]
    let fontFamilies: [String]
    var exportPresets: [LibraryExportPreset]?

    var personalEffects: [SubtitleEffectPreset] {
        effectPresets.filter { !$0.id.hasPrefix("builtin:") }
    }

    var builtInEffects: [SubtitleEffectPreset] {
        effectPresets.filter { $0.id.hasPrefix("builtin:") }
    }
}

enum EffectLibraryItemKind: String, Codable, Sendable {
    case style, effect, voice
    case exportPreset = "export_preset"
}

enum EffectLibraryImportDecision: String, Codable, Sendable {
    case `import`, replace, skip, mergeProfile, asNewVersion
}

struct EffectLibraryImportRow: Decodable, Identifiable, Sendable {
    enum Status: String, Decodable, Sendable {
        case new, identical, conflict
    }

    struct Diagnostic: Decodable, Sendable {
        let code: String
        let message: String
        let line: Int?
    }

    let index: Int
    let kind: EffectLibraryItemKind
    let status: Status
    let name: String
    let sourceName: String
    let canImport: Bool
    let canReplace: Bool
    let canMergeProfile: Bool?
    let canImportAsNewVersion: Bool?
    let voiceSampleCount: Int?
    let voiceModelCount: Int?
    let includesFonts: Bool
    let targetId: String?
    let dslId: String?
    let previousDslId: String?
    let conflictGroupId: Int?
    let conflictReason: String
    let conflictingNames: [String]
    let diagnostics: [Diagnostic]
    let decision: EffectLibraryImportDecision

    var id: Int { index }
}

struct EffectLibraryImportPreview: Decodable, Sendable {
    let id: String
    let rows: [EffectLibraryImportRow]
}

struct EffectLibraryImportResult: Decodable, Sendable {
    enum Status: String, Decodable, Sendable {
        case committed, stale
    }

    let status: Status
    let library: EffectLibraryState?
    let preview: EffectLibraryImportPreview?
}

struct EffectLibraryRequest: Encodable, Sendable {
    let kind: String
    let directory: String
    var id: String?
    var paths: [String]?
    var decisions: [String: EffectLibraryImportDecision]?
    var path: String?
    var styleIds: [String]?
    var effectIds: [String]?
    var exportPresetIds: [String]?
    var includeFonts: Bool?
    var revision: String?
    var presetId: String?
    var name: String?
    var source: String?
    var style: SubtitleAppearance?
    var copy: Bool?
    var itemKind: EffectLibraryItemKind?
}
