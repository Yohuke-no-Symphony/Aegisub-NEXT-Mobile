import AVFoundation
import XCTest
@testable import AegiNextMobile

@MainActor
final class MobileSpeechModelTests: XCTestCase {
    // Opt in by supplying the local fixture directory. Model installation is always isolated from user data.
    private func fixtures() throws -> URL {
        guard let path = ProcessInfo.processInfo.environment["AEGINEXT_SPEECH_FIXTURES"], !path.isEmpty else {
            throw XCTSkip("Set AEGINEXT_SPEECH_FIXTURES to run offline speech integration tests.")
        }
        return URL(filePath: path, directoryHint: .isDirectory)
    }

    private func temporaryRoot() throws -> URL {
        let root = URL.temporaryDirectory.appending(path: "speech-fixtures-\(UUID())", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        return root
    }

    private func input(_ directory: URL) async throws -> SpeechPCM {
        let audio = directory.appending(path: "jfk.wav")
        let tracks = try await AVURLAsset(url: audio).loadTracks(withMediaType: .audio)
        let track = try XCTUnwrap(tracks.first)
        return try await SpeechPCM(source: audio, trackID: track.trackID) { _ in }
    }

    private func run(_ command: SpeechRequest, in directory: URL) async throws -> SpeechResponse {
        let response = try await MobileSpeech.execute(command, root: directory) { _ in }
        if command.action == "analyze" {
            XCTAssertEqual(response.requestedBackend, command.device)
            XCTAssertEqual(response.backend, "cpu")
            XCTAssertNil(response.fallbackReason)
        }
        return response
    }

    private func install(_ kind: String, _ id: String, files: [String], from fixtures: URL, in root: URL) async throws {
        let paths = files.map { fixtures.appending(path: $0).path }
        let imported = try await run(.init(action: "import", kind: kind, id: id, paths: paths), in: root)
        XCTAssertTrue(imported.models?.contains { $0.kind == kind && $0.id == id && $0.installed } == true)
        let selection = try await run(.init(action: "activate", kind: kind, id: id), in: root)
        XCTAssertTrue(selection.models?.contains { $0.kind == kind && $0.id == id && $0.selected } == true)
    }

    private func verifyProject(_ segments: [SpeechSegment], mode: SpeechMode, role: VoiceRole? = nil,
                               fixtures: URL, root: URL) async throws {
        let name = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: name))
        let session = WorkbenchSession(directory: root, defaults: defaults)
        defer {
            session.media.close()
            defaults.removePersistentDomain(forName: name)
        }
        session.initialize(windowID: name)
        try await session.media.open(url: fixtures.appending(path: "jfk.wav"))
        let workspace = session.media.koumori.speech
        workspace.mode = mode
        let before = try XCTUnwrap(session.snapshot)
        let rows = workspace.projectedRows(segments, mode: mode, offset: 0)
        if let role {
            let identity = SpeechIdentity(role)
            for row in rows where !row.tooShort { row.assign(identity, individual: true) }
        }
        let review = workspace.current
        review.load(rows, generation: session.media.koumori.generation, revision: session.previewRevision)
        let texts = review.selected.map(\.text)
        XCTAssertFalse(texts.isEmpty)
        try review.apply(session)
        XCTAssertThrowsError(try review.apply(session))
        let bytes = try session.bytes()
        if let role {
            let library = EffectLibrarySession(directory: session.libraryDirectory)
            _ = try await library.voices(.init(action: "rename", id: role.id, name: "Another name"))
            _ = try await library.voices(.init(action: "color", id: role.id, color: "#112233"))
        }
        let reopened = try EngineSession().open(bytes)
        let tracks = reopened.tracks.filter { !$0.cues.isEmpty }
        XCTAssertEqual(tracks.flatMap(\.cues).map(\.text).sorted(), texts.sorted())
        if let role {
            XCTAssertEqual(reopened.speakers, [SpeechIdentity(role)])
            XCTAssertTrue(tracks.allSatisfy { $0.speakerId == role.id })
            XCTAssertTrue(tracks.flatMap(\.cues).allSatisfy { $0.speakerId == role.id })
        }
        session.undo()
        XCTAssertEqual(session.snapshot?.tracks, before.tracks)
        XCTAssertEqual(session.snapshot?.speakers, before.speakers)
    }

    func testWhisperLocalImportTranscriptionAndExplicitFillPreserveIntervals() async throws {
        let fixtures = try fixtures()
        let root = try temporaryRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let pcm = try await input(fixtures)
        defer { withExtendedLifetime(pcm) {} }
        let queued = try MobileSpeech.selectedModelIDs(root: root)
        XCTAssertNil(queued["whisper"])
        try await install("whisper", "large-v3-q5_0", files: ["ggml-large-v3-q5_0.bin"], from: fixtures, in: root)
        let active = try MobileSpeech.selectedModelIDs(root: root)
        XCTAssertEqual(active["whisper"], "large-v3-q5_0")
        do {
            _ = try await MobileSpeech.execute(.init(action: "analyze", mode: "transcription", pcm: pcm.file.path,
                                                     language: "en", device: "cpu", modelIds: queued), root: root) { _ in }
            XCTFail("A queued request cannot use a model selected after submission.")
        } catch let error as EngineError {
            XCTAssertTrue(error.message.localizedCaseInsensitiveContains("Whisper"), error.message)
        }
        do {
            _ = try await MobileSpeech.execute(.init(action: "analyze", mode: "transcription", pcm: pcm.file.path,
                                                     language: "en", device: "coreml"), root: root) { _ in }
            XCTFail("A missing Core ML encoder must fail without switching to CPU.")
        } catch let error as EngineError {
            XCTAssertTrue(error.message.contains("Core ML"))
        }
        let response = try await run(.init(action: "analyze", mode: "transcription", pcm: pcm.file.path,
                                           language: "en", device: "cpu", modelIds: active), in: root)
        let segments = try XCTUnwrap(response.rows)
        XCTAssertFalse(segments.isEmpty)
        XCTAssertTrue(segments.allSatisfy { $0.start >= 0 && $0.start < $0.end && $0.end <= Double(pcm.samples) / 16000 })
        XCTAssertTrue(segments.map(\.text).joined(separator: " ").lowercased().contains("country"))
        try await verifyProject(segments, mode: .transcription, fixtures: fixtures, root: root)
        let candidate = SpeechSegment(id: UUID().uuidString, start: 0.125, end: 9.75, score: 1, text: "")
        let filled = try await run(.init(action: "analyze", mode: "fill", pcm: pcm.file.path, language: "en",
                                         intervals: [candidate], device: "auto", modelIds: active), in: root)
        let row = try XCTUnwrap(filled.rows?.first)
        XCTAssertEqual(UUID(uuidString: row.id), UUID(uuidString: candidate.id))
        XCTAssertEqual(row.start, candidate.start)
        XCTAssertEqual(row.end, candidate.end)
        XCTAssertTrue(row.text.lowercased().contains("country"))
        let removed = try await run(.init(action: "remove", kind: "whisper", id: "large-v3-q5_0"), in: root)
        XCTAssertFalse(removed.models?.contains { $0.kind == "whisper" && $0.installed } == true)
    }

    func testSpeakerModelsVoiceTrainingRecognitionAndVoxLock() async throws {
        let fixtures = try fixtures()
        let root = try temporaryRoot()
        defer { try? FileManager.default.removeItem(at: root) }
        let pcm = try await input(fixtures)
        defer { withExtendedLifetime(pcm) {} }
        let directory = root.appending(path: "EffectLibrary", directoryHint: .isDirectory)
        let library = EffectLibrarySession(directory: directory)
        try await install("segmentation", "pyannote-3.0", files: ["model.onnx"], from: fixtures, in: root)
        try await install("embedding", "campplus-zh-en", files: ["embedding.onnx"], from: fixtures, in: root)
        let created = try await library.voices(.init(action: "create", name: "Speaker"))
        let role = try XCTUnwrap(created.voices.first)
        let added = try await library.registerVoiceFile(fixtures.appending(path: "jfk.wav"), roleID: role.id)
        let recording = try XCTUnwrap(added.voices.first?.samples.first)
        XCTAssertTrue(recording.eligible)
        let trained = try await library.voices(.init(action: "train", id: role.id, hashes: [recording.hash]))
        let model = try XCTUnwrap(trained.voices.first?.models.first)
        XCTAssertTrue(model.compatible)
        let enabled = try await library.voices(.init(action: "applyModel", id: role.id, modelId: model.id))
        XCTAssertTrue(enabled.voices.first?.models.first?.active == true)
        var request = SpeechRequest(action: "analyze", mode: "speakers", pcm: pcm.file.path,
                                    device: "cpu", library: directory.path, modelIds: try MobileSpeech.selectedModelIDs(root: root))
        let analysis = try await run(request, in: root)
        let turns = try XCTUnwrap(analysis.rows)
        defer { SpeechReview.removeExcerpts(turns) }
        XCTAssertFalse(turns.isEmpty)
        XCTAssertTrue(turns.contains { $0.speakerId.flatMap(UUID.init(uuidString:)) == role.id })
        try await install("extraction", "voxlock-v2", files: ["voxlock_enroll.onnx", "voxlock_chunk.onnx"],
                          from: fixtures, in: root)
        request.modelIds = try MobileSpeech.selectedModelIDs(root: root)
        request.speakerId = role.id.uuidString
        let targeted = try await run(request, in: root)
        let isolated = try XCTUnwrap(targeted.rows)
        defer { SpeechReview.removeExcerpts(isolated) }
        XCTAssertFalse(isolated.isEmpty)
        XCTAssertTrue(isolated.allSatisfy { $0.speakerId.flatMap(UUID.init(uuidString:)) == role.id })
        let path = try XCTUnwrap(isolated.compactMap(\.isolatedAudioPath).first)
        let output = try AVAudioFile(forReading: URL(filePath: path))
        XCTAssertGreaterThan(output.length, 0)
        XCTAssertEqual(output.fileFormat.sampleRate, 16000)
        XCTAssertEqual(output.fileFormat.channelCount, 1)
        try await verifyProject(isolated, mode: .speakers, role: role, fixtures: fixtures, root: root)
    }
}
