import Foundation

struct MobileVideoPreset: Codable, Identifiable, Equatable, Sendable {
    let id: UUID
    var name: String
    var height: Int?
    var quality: BurnInQuality
    var videoBitrate: Int?
    var audioBitrate: Int?
    var muteAudio = false
    var encoder: BurnInEncoder?
    // Match local-only options to the exact portable settings last saved by this device.
    var librarySettings: SettingsJSON?

    var options: BurnInOptions {
        BurnInOptions(height: height, quality: quality, videoBitrate: videoBitrate,
                      audioBitrate: audioBitrate, muteAudio: muteAudio, encoder: encoder)
    }

    static func fromDesktop(_ row: SettingsJSON) -> Self? {
        guard let identifier = row["id"]?.text.flatMap(UUID.init(uuidString:)), let name = row["name"]?.text,
              let settings = row["settings"], let codec = settings["codec"]?.text?.lowercased(),
              ["auto", "h264"].contains(codec),
              ["mp4", "auto"].contains(settings["container"]?.text?.lowercased() ?? "auto"),
              ["aac", "copy", "none"].contains(settings["audioMode"]?.text?.lowercased() ?? "") else { return nil }
        let crf = settings["quality"]?.integer ?? settings["crf"]?.integer ?? 20
        let video = settings["videoBitrate"]?.integer
        let quality: BurnInQuality = crf < 19 ? .high : (crf > 24 ? .small : .balanced)
        let usesBitrate = ["vbr", "cbr"].contains(settings["rateControlMode"]?.text?.lowercased() ?? "")
        return Self(id: identifier, name: name, height: nil, quality: quality, videoBitrate: usesBitrate ? video : nil,
                    audioBitrate: settings["audioBitrate"]?.integer,
                    muteAudio: settings["audioMode"]?.text?.lowercased() == "none",
                    encoder: settings["encodingMode"]?.text?.lowercased() == "hardware" ? .hardware : .automatic)
    }

    func libraryRow(editing row: LibraryExportPreset?, previous: Self?) -> SettingsJSON {
        let newRow = desktopRow(version: 3)
        guard let row, let previous, case .object(var settings) = row.settings,
              case .object(let generated)? = newRow["settings"] else { return newRow }
        let encoderChanged = (encoder ?? .automatic) != (previous.encoder ?? .automatic)
        if encoderChanged { settings["encodingMode"] = generated["encodingMode"] }
        if encoderChanged || quality != previous.quality || videoBitrate != previous.videoBitrate {
            settings["rateControlMode"] = generated["rateControlMode"]
            settings["videoBitrate"] = generated["videoBitrate"]
        }
        if quality != previous.quality {
            settings["quality"] = .number(quality == .high ? 18 : quality == .small ? 25 : 20)
        }
        if muteAudio != previous.muteAudio { settings["audioMode"] = generated["audioMode"] }
        if audioBitrate != previous.audioBitrate { settings["audioBitrate"] = generated["audioBitrate"] }
        return newRow.replacing(["settings"][...], with: .object(settings))
    }

    func desktopRow(version: Int) -> SettingsJSON {
        var settings: [String: SettingsJSON] = [
            "codec": .string("H264"), "encodingMode": .string(encoder == .hardware ? "HARDWARE" : "SOFTWARE"),
            "rateControlMode": .string("VBR"), "preset": .string("medium"),
            "videoBitrate": .number(Double(videoBitrate ?? Int(quality.bitrate1080p))),
            "audioMode": .string(muteAudio ? "None" : "Aac"), "audioBitrate": .number(Double(audioBitrate ?? 160_000))
        ]
        settings[version == 1 ? "crf" : "quality"] = .number(20)
        if version >= 3 { settings["container"] = .string("MP4") }
        return .object(["id": .string(id.uuidString), "name": .string(name), "settings": .object(settings)])
    }
}
