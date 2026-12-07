import CoreGraphics
import Foundation

struct EffectScriptToken: Decodable, Sendable {
    let start: Int
    let length: Int
    let kind: String
}

struct MobileEffectScriptCompletion: Decodable, Equatable, Sendable {
    let start: Int
    let length: Int
    let insertion: String
    let label: String
    let hintText: String
}

struct EffectScriptAnalysis: Decodable, Sendable {
    let tokens: [EffectScriptToken]
    let completions: [MobileEffectScriptCompletion]
}

struct EffectScriptDiagnostic: Decodable, Equatable, Sendable {
    let message: String
    let line: Int
    let column: Int
}

struct EffectScriptPreviewParameter: Decodable, Identifiable, Sendable {
    struct Choice: Decodable, Hashable, Sendable {
        let label: String
        let value: String
    }

    let name: String
    let label: String?
    let kind: String
    let defaultValue: String
    let options: [Choice]
    let suggestions: [Choice]

    var id: String { name }
    var title: String { label ?? name }
}

struct EffectScriptPreviewPreparation: Decodable, Sendable {
    let id: String?
    let width: Int
    let height: Int
    let parameters: [EffectScriptPreviewParameter]
    let diagnostic: EffectScriptDiagnostic?
}

struct EffectScriptPreviewInput: Hashable, Sendable {
    let source: String
    let text: String
    let duration: MediaTimestamp
    let styleId: String?
    let parameters: [String: String]
}

actor EffectScriptEditingSession {
    private var session: EngineSession?

    func analyze(_ source: String, caret: Int?, includeTokens: Bool, language: String) throws -> EffectScriptAnalysis {
        let request = AnalysisRequest(source: source, caret: caret, includeTokens: includeTokens, language: language)
        return try engine().query(request, as: EffectScriptAnalysis.self)
    }

    func prepare(_ input: EffectScriptPreviewInput, library: URL) throws -> EffectScriptPreviewPreparation {
        try engine().query(PreparationRequest(directory: library.path, source: input.source, text: input.text,
                                              duration: input.duration, styleId: input.styleId, parameters: input.parameters),
                           as: EffectScriptPreviewPreparation.self)
    }

    func render(_ id: String, time: Double, width: Int, height: Int) throws -> CGImage? {
        try engine().renderEffectScriptPreview(id: id, time: time, width: width, height: height)
    }

    private func engine() throws -> EngineSession {
        if let session { return session }
        let session = try EngineSession()
        self.session = session
        return session
    }

    private struct AnalysisRequest: Encodable {
        var kind = "analyzeEffectScript"
        let source: String
        let caret: Int?
        let includeTokens: Bool
        let language: String
    }

    private struct PreparationRequest: Encodable {
        var kind = "prepareEffectScriptPreview"
        let directory: String
        let source: String
        let text: String
        let duration: MediaTimestamp
        let styleId: String?
        let parameters: [String: String]
    }
}
