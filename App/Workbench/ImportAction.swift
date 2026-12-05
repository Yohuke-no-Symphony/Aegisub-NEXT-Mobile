import UniformTypeIdentifiers

enum ImportAction {
    case project, media, styles, subtitles, saveDirectory, projectDirectory, projectAuthorization
    case mergeProjects

    var types: [UTType] {
        switch self {
        case .project, .projectAuthorization:
            [WorkbenchDocument.projectType, .json]
        case .mergeProjects:
            [WorkbenchDocument.projectType]
        case .media:
            [.movie, .audio, .mpeg4Movie, .quickTimeMovie]
        case .subtitles:
            [WorkbenchDocument.assType, WorkbenchDocument.srtType, WorkbenchDocument.lrcType, .plainText]
        case .saveDirectory, .projectDirectory:
            [.folder]
        case .styles:
            [WorkbenchDocument.styleType, WorkbenchDocument.assType, .zip, .plainText]
        }
    }
}
