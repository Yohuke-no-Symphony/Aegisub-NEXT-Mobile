import UniformTypeIdentifiers

enum ImportAction {
    case project, media, styles

    var types: [UTType] {
        switch self {
        case .project:
            [WorkbenchDocument.projectType, .json]
        case .media:
            [.movie, .audio, .mpeg4Movie, .quickTimeMovie]
        case .styles:
            [WorkbenchDocument.styleType, WorkbenchDocument.assType, .zip, .plainText]
        }
    }
}
