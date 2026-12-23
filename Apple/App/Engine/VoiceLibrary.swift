import AVFoundation
import Foundation

struct VoiceRole: Decodable, Identifiable, Sendable {
    let id: UUID
    let name: String
    let color: String
    let samples: [VoiceSample]
    let models: [VoiceVersion]
}

struct VoiceSample: Decodable, Identifiable, Sendable {
    let hash: String
    let duration: Double
    let eligible: Bool
    let fileName: String?
    let source: String?
    let start: Double?
    let end: Double?
    let peaks: [Float]
    var id: String { hash }
}

struct VoiceVersion: Decodable, Identifiable, Sendable {
    let id: UUID
    let version: Int
    let count: Int
    let extractor: String
    let compatible: Bool
    let active: Bool
    let consistency: Double?
}

struct VoiceLibraryState: Decodable, Sendable {
    let voices: [VoiceRole]
    let extractor: String?
}

struct VoiceRequest: Encodable, Sendable {
    var kind = "voiceLibrary"
    var directory: String?
    var root: String?
    var summary: Bool?
    var action: String?
    var id: UUID?
    var name: String?
    var color: String?
    var path: String?
    var source: String?
    var fileName: String?
    var startUs: Int64?
    var endUs: Int64?
    var hash: String?
    var hashes: [String]?
    var modelId: UUID?
    var modelIds: [UUID]?
}

extension WorkbenchSession {
    func listVoices() throws -> [VoiceRole] {
        try EngineSession().query(VoiceRequest(kind: "voices", directory: libraryDirectory.path,
                                              root: directory.path, summary: true), as: VoiceLibraryState.self).voices
    }

    func registerVoiceTurn(roleID: UUID, startUs: Int64, endUs: Int64) {
        Task {
            do {
                _ = try await registerVoiceRange(roleID: roleID, start: Double(startUs) / 1e6,
                                                 end: Double(endUs) / 1e6, source: "utterance")
            } catch is CancellationError {
                return
            } catch {
                errorMessage = EffectLibraryText.localized(error.localizedDescription)
            }
        }
    }

    func registerVoiceRange(roleID: UUID, start: Double, end: Double, source: String) async throws -> VoiceLibraryState {
        guard let url = media.sourceURL, let track = media.selectedAudioTrackID,
              let range = TimelineRange(start, end)?.mediaRange(offset: playbackOffset, duration: media.duration)
        else { throw MediaError.unableToRead }
        let input = try await media.koumori.audio(source: url, trackID: track) { _ in }
        defer { withExtendedLifetime(input) {} }
        guard media.sourceURL == url, media.selectedAudioTrackID == track else { throw CancellationError() }
        let store = EffectLibrarySession(directory: libraryDirectory)
        return try await store.voices(VoiceRequest(action: "addSample", id: roleID, path: input.file.path,
                                                   source: source, fileName: url.lastPathComponent,
                                                   startUs: Int64((range.lowerBound * 1e6).rounded()),
                                                   endUs: Int64((range.upperBound * 1e6).rounded())))
    }
}
