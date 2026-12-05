import AVFoundation

struct MediaStreamOption: Identifiable, Equatable {
    let id: Int
    let isVideo: Bool
    let language: String?

    var title: String {
        if let language, !language.isEmpty {
            return String(localized: "流 \\(id) · \\(language)")
        }
        return String(localized: "流 \\(id)")
    }
}

struct MediaRelinkRequest: Identifiable {
    let id: UUID
    let url: URL
    let streams: [MediaStreamOption]
    let initialVideo: Int?
    let initialAudio: Int?
}
