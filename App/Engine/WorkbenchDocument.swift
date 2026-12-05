import SwiftUI
import UniformTypeIdentifiers

struct WorkbenchDocument: FileDocument {
    static let projectType = UTType(exportedAs: "com.yosymph.aeginext.project", conformingTo: .json)
    static let assType = UTType(importedAs: "com.yosymph.aeginext.ass", conformingTo: .plainText)
    static let srtType = UTType(filenameExtension: "srt", conformingTo: .plainText) ?? .plainText
    static let lrcType = UTType(importedAs: "com.yosymph.aeginext.lrc", conformingTo: .plainText)
    static let styleType = UTType(importedAs: "com.yosymph.aeginext.styles", conformingTo: .zip)
    static let readableContentTypes = [projectType, assType, srtType, lrcType, SettingsPackage.type]

    var bytes: Data

    init(bytes: Data) {
        self.bytes = bytes
    }

    init(configuration: ReadConfiguration) throws {
        guard let bytes = configuration.file.regularFileContents else {
            throw CocoaError(.fileReadCorruptFile)
        }
        self.bytes = bytes
    }

    func fileWrapper(configuration: WriteConfiguration) throws -> FileWrapper {
        FileWrapper(regularFileWithContents: bytes)
    }
}
