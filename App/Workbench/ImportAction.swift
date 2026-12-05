import UniformTypeIdentifiers

enum ImportAction {
    case project, media, styles, subtitles, saveDirectory, projectDirectory, projectAuthorization

    var types: [UTType] {
        switch self {
        case .project, .projectAuthorization:
            [WorkbenchDocument.projectType, .json]
        case .media:
            [.movie, .audio, .mpeg4Movie, .quickTimeMovie]
        case .subtitles:
            [WorkbenchDocument.assType, WorkbenchDocument.srtType, .plainText]
        case .saveDirectory, .projectDirectory:
            [.folder]
        case .styles:
            [WorkbenchDocument.styleType, WorkbenchDocument.assType, .zip, .plainText]
        }
    }
}
