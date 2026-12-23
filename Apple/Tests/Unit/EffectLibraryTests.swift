import CoreGraphics
import CryptoKit
import XCTest
@testable import AegiNextMobile

final class EffectLibraryTests: XCTestCase {
    private let desktopStyleID = "a7837094-bd3c-4afa-aca3-27f56f32e98d"
    private let desktopEffectID = "dff90375-b5a0-46a2-b47a-6af17d0ecb65"
    private let desktopStyleName = "桌面样式 / Desktop style"
    private let desktopFont = "Noto Sans Arabic"
    private let desktopFontSHA256 = "63111b5b2e074dd48cc67692e0a2726d86ee94c1c37fe8598257b7b4e87e869e"

    func testVoiceRegistrationAndPackagePreviewDoNotTouchProject() throws {
        try withDirectories { root, library in
            let engine = try EngineSession()
            let project = try engine.save()
            let raw = try engine.request(VoiceRequest(directory: library.path, action: "create", name: "甲"))
            let created = try JSONDecoder().decode(VoiceLibraryState.self, from: raw)
            let role = try XCTUnwrap(created.voices.first)
            let file = root.appending(path: "voice.f32")
            let signal = [Float](repeating: 0.2, count: 64_000)
            try signal.withUnsafeBytes { try Data($0).write(to: file) }
            let added = try engine.request(VoiceRequest(directory: library.path, action: "addSample", id: role.id,
                                                        path: file.path, source: "file", fileName: "voice.wav"))
            let data = try JSONDecoder().decode(VoiceLibraryState.self, from: added)
            let sample = try XCTUnwrap(data.voices.first?.samples.first)
            XCTAssertEqual(sample.duration, 4)
            XCTAssertFalse(sample.peaks.isEmpty)
            let target = root.appending(path: "newLibrary", directoryHint: .isDirectory)
            let path = root.appending(path: "portable.aegivoice")
            _ = try engine.request(VoiceRequest(directory: library.path, action: "export", id: role.id, path: path.path,
                                                hashes: [sample.hash]))
            let preview = try prepare([path], in: engine, target)
            let row = try XCTUnwrap(preview.rows.first)
            XCTAssertEqual(row.kind, .voice)
            XCTAssertEqual(row.voiceSampleCount, 1)
            _ = try commit(preview, decisions: [String(row.index): .import], in: engine, target)
            let loaded = try engine.query(VoiceRequest(kind: "voices", directory: target.path), as: VoiceLibraryState.self)
            XCTAssertEqual(loaded.voices.first?.samples.first?.hash, sample.hash)
            XCTAssertEqual(try engine.save(), project)
        }
    }

    func testDesktopPackageAndIndependentScriptRoundTripPreserveSavedResources() throws {
        try withDirectories { root, library in
            let engine = try EngineSession()
            _ = try engine.apply(EngineCommand(kind: "appendTrack", name: "Current project"))
            let project = try engine.save()
            let source = try makeScript("independent-script", at: root.appending(path: "Independent.aegifx"))
            let ass = root.appending(path: "Independent.ASS")
            try Data("""
                [Script Info]
                ScriptType: v4.00+
                PlayResX: 640
                PlayResY: 360
                [V4+ Styles]
                Format: Name, Fontname, Fontsize, PrimaryColour
                Style: Independent style,Missing Test Font,28,&H800000FF
                """.utf8).write(to: ass)
            let firstState = try state(in: engine, library)

            let preview = try prepare([try desktopPackage(), source, ass], in: engine, library)
            XCTAssertEqual(preview.rows.map(\.kind), [.style, .effect, .effect, .style])
            XCTAssertEqual(preview.rows.map(\.decision), [.import, .import, .import, .import])
            XCTAssertEqual(preview.rows.map(\.sourceName), ["DesktopEffectLibrary.aegilibrary",
                                                          "DesktopEffectLibrary.aegilibrary", "Independent.aegifx", "Independent.ASS"])
            XCTAssertEqual(preview.rows.map(\.includesFonts), [true, false, false, false])
            XCTAssertEqual(try state(in: engine, library).revision, firstState.revision)

            try Data("invalid source after analysis".utf8).write(to: source)
            let assRow = try XCTUnwrap(preview.rows.first { $0.sourceName == "Independent.ASS" })
            let imported = try XCTUnwrap(commit(preview, decisions: [String(assRow.index): .skip],
                                                in: engine, library).library)
            XCTAssertEqual(imported.stylePresets.map(\.id), [desktopStyleID])
            XCTAssertEqual(imported.fontFamilies, [desktopFont])
            let effect = try XCTUnwrap(imported.effectPresets.first { $0.id == desktopEffectID })
            XCTAssertTrue(effect.source.contains("effect \"desktop-library-fixture\" version 3"))
            XCTAssertTrue(imported.effectPresets.contains { $0.source.contains("effect \"independent-script\" version 3") })
            XCTAssertEqual(try fontHashes(in: library), [desktopFontSHA256])

            let beforeEdit = try savedStyle(in: library)
            let oldStyle = try XCTUnwrap(beforeEdit["style"] as? [String: Any])
            let fill = try XCTUnwrap(oldStyle["fill"] as? [String: Double])
            XCTAssertEqual(fill["red"], 1.125)
            XCTAssertEqual(fill["green"], 0.123456789)
            XCTAssertEqual((beforeEdit["timingPostProcessor"] as? [String: Any])?["biasPercent"] as? Int, 74)
            let edited = try write(EffectLibraryRequest(kind: "saveLibraryStyle", directory: library.path,
                                                       presetId: desktopStyleID, name: "Renamed style",
                                                       style: SubtitleAppearance(bold: true)),
                                   in: engine, as: EffectLibraryState.self)
            XCTAssertEqual(edited.stylePresets.first?.id, desktopStyleID)
            let afterEdit = try savedStyle(in: library)
            var expectedStyle = oldStyle
            expectedStyle["bold"] = true
            XCTAssertEqual(NSDictionary(dictionary: expectedStyle), afterEdit["style"] as? NSDictionary)
            XCTAssertEqual(beforeEdit["timingPostProcessor"] as? NSDictionary,
                           afterEdit["timingPostProcessor"] as? NSDictionary)

            let output = root.appending(path: "Mobile.aegilibrary")
            _ = try engine.request(EffectLibraryRequest(kind: "exportEffectLibrary", directory: library.path, path: output.path,
                                                       styleIds: [desktopStyleID], effectIds: [desktopEffectID],
                                                       includeFonts: true, revision: edited.revision))
            let reopened = try EngineSession()
            let destination = root.appending(path: "reopen/library", directoryHint: .isDirectory)
            let exportedPreview = try prepare([output], in: reopened, destination)
            let reimported = try XCTUnwrap(commit(exportedPreview, in: reopened, destination).library)
            XCTAssertEqual(reimported.stylePresets, edited.stylePresets)
            XCTAssertEqual(reimported.effectPresets.first { $0.id == desktopEffectID }, effect)
            XCTAssertFalse(reimported.effectPresets.contains { $0.source.contains("independent-script") })
            XCTAssertEqual(NSDictionary(dictionary: try savedStyle(in: destination)), NSDictionary(dictionary: afterEdit))
            XCTAssertEqual(try fontHashes(in: destination), [desktopFontSHA256])
            XCTAssertEqual(try state(in: EngineSession(), destination).revision, reimported.revision)
            XCTAssertEqual(try engine.save(), project)
            XCTAssertTrue(try engine.state(library: library).canUndo)
        }
    }

    func testStaleImportRefreshesConflictsAndRequiresAnotherConfirmation() throws {
        try withDirectories { root, library in
            let engine = try EngineSession()
            let local = try write(EffectLibraryRequest(kind: "saveLibraryStyle", directory: library.path,
                                                      name: desktopStyleName, style: SubtitleAppearance(fontSize: 41)),
                                  in: engine, as: EffectLibraryState.self)
            let localID = try XCTUnwrap(local.stylePresets.first?.id)
            let path = try desktopPackage()
            let first = try prepare([path], in: engine, library)
            let oldRow = try XCTUnwrap(first.rows.first { $0.kind == .style })
            XCTAssertEqual(oldRow.status, .conflict)
            XCTAssertEqual(oldRow.decision, .skip)
            XCTAssertEqual(oldRow.targetId, localID)
            XCTAssertTrue(oldRow.canReplace)

            let other = try EngineSession()
            let changed = try write(EffectLibraryRequest(kind: "saveLibraryStyle", directory: library.path, name: "Concurrent edit"),
                                    in: other, as: EffectLibraryState.self)
            let stale = try commit(first, decisions: [String(oldRow.index): .replace], in: engine, library)
            XCTAssertEqual(stale.status, .stale)
            let refreshed = try XCTUnwrap(stale.preview)
            XCTAssertNotEqual(refreshed.id, first.id)
            XCTAssertEqual(try state(in: engine, library).revision, changed.revision)
            let refreshedRow = try XCTUnwrap(refreshed.rows.first { $0.kind == .style })
            XCTAssertEqual(refreshedRow.decision, .skip)
            let confirmed = try commit(refreshed, decisions: [String(refreshedRow.index): .replace], in: engine, library)
            XCTAssertEqual(confirmed.status, .committed)
            let final = try XCTUnwrap(confirmed.library)
            XCTAssertEqual(final.stylePresets.first { $0.name == desktopStyleName }?.id, localID)
            XCTAssertEqual(final.stylePresets.first { $0.id == localID }?.style.fontSize, 47.125)
            XCTAssertTrue(final.stylePresets.contains { $0.name == "Concurrent edit" })
            let duplicate = try prepare([path], in: engine, library)
            XCTAssertTrue(duplicate.rows.allSatisfy { $0.status == .identical && $0.decision == .skip })

            _ = try engine.request(EffectLibraryRequest(kind: "discardEffectLibraryImport", directory: library.path, id: duplicate.id))
            XCTAssertThrowsError(try commit(duplicate, in: engine, library))
            let corrupt = root.appending(path: "Corrupt.aegilibrary")
            try Data("Not a ZIP".utf8).write(to: corrupt)
            XCTAssertThrowsError(try prepare([path, corrupt], in: engine, library))
            XCTAssertEqual(try state(in: engine, library).revision, final.revision)
        }
    }

    func testAnalysisKeepsUTF16RangesAcrossEmojiAndCRLF() throws {
        let engine = try EngineSession()
        let source = "# 🧑‍🎨 keyword\r\neffect \"test\" version 3\r\nshort-clip compress\r\n" +
            "scope whole current\r\nsegment hold flex 1\r\n    at 0 op"
        let text = source as NSString
        let result = try engine.query(ScriptRequest(kind: "analyzeEffectScript", source: source,
                                                    caret: text.length, language: "en"), as: Analysis.self)
        let comment = try XCTUnwrap(result.tokens.first { $0.kind == "comment" })
        XCTAssertEqual(text.substring(with: NSRange(location: comment.start, length: comment.length)), "# 🧑‍🎨 keyword")
        let quoted = try XCTUnwrap(result.tokens.first { $0.kind == "string" })
        XCTAssertEqual(quoted.start, text.range(of: "\"test\"").location)
        XCTAssertEqual(quoted.length, 6)
        let completion = try XCTUnwrap(result.completions.first { $0.insertion == "opacity" })
        XCTAssertEqual(completion.start, text.length - 2)
        XCTAssertEqual(completion.length, 2)
        XCTAssertFalse(completion.hintText.isEmpty)
        let commentCaret = try engine.query(ScriptRequest(kind: "analyzeEffectScript", source: source,
                                                          caret: comment.length, includeTokens: false, language: "en"),
                                            as: Analysis.self)
        XCTAssertTrue(commentCaret.completions.isEmpty)
        XCTAssertTrue(commentCaret.tokens.isEmpty)
    }

    func testPreviewUsesTypedOverridesWithoutChangingProjectOrPreset() throws {
        try withDirectories { _, library in
            let engine = try EngineSession()
            let seed = try prepare([try desktopPackage()], in: engine, library)
            let imported = try XCTUnwrap(commit(seed, in: engine, library).library)
            let preset = try XCTUnwrap(imported.effectPresets.first { $0.id == desktopEffectID })
            let project = try engine.save()
            var request = ScriptRequest(kind: "prepareEffectScriptPreview", directory: library.path,
                                        source: preset.source, text: "العربية",
                                        duration: MediaTimestamp(numerator: 1, denominator: 1), styleId: desktopStyleID)
            let first = try engine.query(request, as: Preview.self)
            XCTAssertNil(first.diagnostic)
            XCTAssertEqual(first.width * 9, first.height * 16)
            XCTAssertEqual(first.parameters.first?.name, "amount")
            XCTAssertEqual(first.parameters.first?.defaultValue, "0.25")
            XCTAssertEqual(first.parameters.first?.options.map(\.value), ["0.25", "0.5"])
            let firstID = try XCTUnwrap(first.id)
            XCTAssertEqual(try opacity(in: engine, previewID: firstID), 0.25)

            request.parameters = ["amount": "0.5"]
            let changed = try engine.query(request, as: Preview.self)
            XCTAssertNil(changed.diagnostic)
            XCTAssertEqual(try opacity(in: engine, previewID: XCTUnwrap(changed.id)), 0.5)
            XCTAssertThrowsError(try opacity(in: engine, previewID: firstID))
            request.source = preset.source.replacingOccurrences(of: "version 3", with: "version 2")
            let broken = try engine.query(request, as: Preview.self)
            XCTAssertNil(broken.id)
            XCTAssertEqual(broken.diagnostic?.line, 1)
            XCTAssertEqual(try engine.save(), project)
            let inLibrary = try state(in: engine, library)
            XCTAssertEqual(inLibrary.revision, imported.revision)
            XCTAssertEqual(inLibrary.effectPresets.first { $0.id == desktopEffectID }, preset)
        }
    }

    func testStylePreviewRendersTheDraftWithoutSavingIt() throws {
        try withDirectories { _, library in
            let engine = try EngineSession()
            let imported = try prepare([try desktopPackage()], in: engine, library)
            let original = try XCTUnwrap(commit(imported, in: engine, library).library)
            let project = try engine.save()
            let saved = try savedStyle(in: library)
            let text = "العربية"
            let baseline = LibraryStylePreviewRequest(directory: library.path, presetId: desktopStyleID,
                                                      style: SubtitleAppearance(), text: text)
            let draft = LibraryStylePreviewRequest(directory: library.path, presetId: desktopStyleID,
                                                   style: SubtitleAppearance(fontSize: 80.125, bold: true,
                                                                             colorHex: "#00FF00", position: "TOP_LEFT"),
                                                   text: text)
            let frame = try engine.query(draft, as: ProjectFrame.self)
            let sample = try XCTUnwrap(frame.cues.first)
            XCTAssertEqual(frame.width * 9, frame.height * 16)
            XCTAssertEqual(sample.text, text)
            XCTAssertEqual(sample.style?.fontFamily, desktopFont)
            XCTAssertEqual(sample.style?.fontSize, 80.125)
            XCTAssertEqual(sample.style?.bold, true)
            XCTAssertEqual(sample.style?.colorHex, "#00FF00")
            XCTAssertEqual(sample.style?.position, "TOP_LEFT")

            if engine.hasSharedRenderer {
                let before = try engine.renderLibraryStylePreview(baseline)
                let after = try XCTUnwrap(engine.renderLibraryStylePreview(draft))
                let pixels = try XCTUnwrap(after.dataProvider?.data) as Data
                XCTAssertEqual(after.width, draft.previewWidth)
                XCTAssertEqual(after.height, draft.previewHeight)
                XCTAssertTrue(pixels.contains { $0 != 0 })
                XCTAssertNotEqual(before?.dataProvider?.data as Data?, pixels)
            }

            XCTAssertEqual(try state(in: engine, library).revision, original.revision)
            XCTAssertEqual(NSDictionary(dictionary: try savedStyle(in: library)), NSDictionary(dictionary: saved))
            XCTAssertEqual(try engine.save(), project)
        }
    }

    private func opacity(in engine: EngineSession, previewID: String) throws -> Double {
        let request = ScriptRequest(kind: "effectScriptPreviewFrame", id: previewID,
                                    time: MediaTimestamp(numerator: 1, denominator: 2))
        let frame = try engine.query(request, as: ProjectFrame.self)
        return try XCTUnwrap(frame.cues.first?.opacity)
    }

    private func desktopPackage() throws -> URL {
        try XCTUnwrap(Bundle(for: Self.self).url(forResource: "DesktopEffectLibrary", withExtension: "aegilibrary"))
    }

    private func withDirectories(_ test: (URL, URL) throws -> Void) throws {
        let root = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: root) }
        try test(root, root.appending(path: "library", directoryHint: .isDirectory))
    }

    private func state(in engine: EngineSession, _ directory: URL) throws -> EffectLibraryState {
        try engine.query(EffectLibraryRequest(kind: "effectLibrary", directory: directory.path), as: EffectLibraryState.self)
    }

    private func prepare(_ inputs: [URL], in engine: EngineSession, _ directory: URL) throws -> EffectLibraryImportPreview {
        try engine.query(EffectLibraryRequest(kind: "prepareEffectLibraryImport", directory: directory.path,
                                             paths: inputs.map(\.path)), as: EffectLibraryImportPreview.self)
    }

    private func commit(_ preview: EffectLibraryImportPreview, decisions: [String: EffectLibraryImportDecision] = [:],
                        in engine: EngineSession, _ directory: URL) throws -> EffectLibraryImportResult {
        try write(EffectLibraryRequest(kind: "commitEffectLibraryImport", directory: directory.path, id: preview.id,
                                       decisions: decisions), in: engine, as: EffectLibraryImportResult.self)
    }

    private func write<Result: Decodable>(_ request: EffectLibraryRequest, in engine: EngineSession,
                                           as type: Result.Type) throws -> Result {
        try JSONDecoder().decode(type, from: engine.request(request))
    }

    private func makeScript(_ id: String, at url: URL) throws -> URL {
        let source = """
            effect "\(id)" version 3
            short-clip compress
            scope whole current
                segment sample flex 1
                    at 0 opacity 0
                    at 1 opacity 1
                end
            end
            """
        try Data(source.utf8).write(to: url)
        return url
    }

    private func savedStyle(in directory: URL) throws -> [String: Any] {
        let files = try FileManager.default.contentsOfDirectory(at: directory.appending(path: "styles"),
                                                                includingPropertiesForKeys: nil)
        for file in files where file.pathExtension == "json" {
            let json = try JSONSerialization.jsonObject(with: Data(contentsOf: file)) as? [String: Any]
            let rows = json?["presets"] as? [[String: Any]] ?? []
            if let style = rows.first(where: { $0["id"] as? String == desktopStyleID }) { return style }
        }
        return try XCTUnwrap(nil as [String: Any]?, "Missing desktop style metadata")
    }

    private func fontHashes(in directory: URL) throws -> [String] {
        let fonts = directory.deletingLastPathComponent().appending(path: "fonts")
        let files = try FileManager.default.contentsOfDirectory(at: fonts, includingPropertiesForKeys: nil)
        return try files.filter { $0.pathExtension == "font" }.map { file in
            SHA256.hash(data: try Data(contentsOf: file)).map { String(format: "%02x", $0) }.joined()
        }
    }
}

private struct ScriptRequest: Encodable {
    let kind: String
    var directory: String?
    var id: String?
    var source: String?
    var caret: Int?
    var includeTokens: Bool?
    var language: String?
    var text: String?
    var duration: MediaTimestamp?
    var styleId: String?
    var parameters: [String: String]?
    var time: MediaTimestamp?
}

private struct Analysis: Decodable {
    let tokens: [Token]
    let completions: [Completion]

    struct Token: Decodable {
        let start: Int
        let length: Int
        let kind: String
    }

    struct Completion: Decodable {
        let start: Int
        let length: Int
        let insertion: String
        let hintText: String
    }
}

private struct Preview: Decodable {
    let id: String?
    let width: Int
    let height: Int
    let parameters: [Parameter]
    let diagnostic: Diagnostic?

    struct Parameter: Decodable {
        let name: String
        let defaultValue: String
        let options: [Option]
    }

    struct Option: Decodable {
        let value: String
    }

    struct Diagnostic: Decodable {
        let line: Int
    }
}
