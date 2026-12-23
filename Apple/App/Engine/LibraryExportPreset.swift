import Foundation

struct LibraryExportPreset: Decodable, Identifiable, Sendable {
    let id: String
    let name: String
    let settings: SettingsJSON

    var mobile: MobileVideoPreset? {
        .fromDesktop(.object(["id": .string(id), "name": .string(name), "settings": settings]))
    }
}

struct LibraryVideoRequest: Encodable {
    let kind = "videoPresets"
    let directory: String
    let action: String
    let exportPresets: SettingsJSON?
    let id: UUID?
}

struct LibraryVideoResponse: Decodable {
    let presets: [LibraryExportPreset]
}
