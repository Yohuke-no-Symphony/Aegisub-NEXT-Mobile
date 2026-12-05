import AVFoundation
import Foundation

enum BurnInQuality: String, CaseIterable, Identifiable, Codable, Sendable {
    case small
    case balanced
    case high

    var id: Self { self }

    var bitrate1080p: Double {
        switch self {
        case .small: 3_000_000
        case .balanced: 7_000_000
        case .high: 14_000_000
        }
    }
}

struct BurnInOptions: Codable, Sendable {
    var height: Int? = nil
    var quality: BurnInQuality = .balanced
    var videoBitrate: Int?
    var audioBitrate: Int?
    var muteAudio = false
}

enum MediaError: LocalizedError {
    case emptyMedia
    case missingStream(AVMediaType, Int)
    case noVideo
    case unsupportedHDR
    case unableToRead
    case unableToWrite
    case exportInProgress
    case destinationExists

    var errorDescription: String? {
        switch self {
        case .emptyMedia: String(localized: "The media file has no playable tracks.")
        case .missingStream(let type, let index):
            type == .video ? String(localized: "找不到视频流 \(index)。") : String(localized: "找不到音频流 \(index)。")
        case .noVideo: String(localized: "Video export requires a video track.")
        case .unsupportedHDR: String(localized: "This version exports SDR sources. Convert the HDR source to SDR first.")
        case .unableToRead: String(localized: "The media reader could not decode this file.")
        case .unableToWrite: String(localized: "The video encoder could not finish the export.")
        case .exportInProgress: String(localized: "There is already a video export in progress.")
        case .destinationExists: String(localized: "A file already exists at the export destination.")
        }
    }
}
