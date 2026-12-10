import Foundation

struct VideoExportStorage: Sendable {
    let directory: URL

    var historyURL: URL { directory.appending(path: "history.json") }

    func jobDirectory(_ id: UUID) -> URL {
        directory.appending(path: id.uuidString, directoryHint: .isDirectory)
    }

    func stagingDirectory(_ id: UUID) -> URL {
        directory.appending(path: ".staging-" + id.uuidString, directoryHint: .isDirectory)
    }

    func prepare(_ submission: VideoExportPreparation, id: UUID, created: Date) throws -> VideoExportJob {
        let staging = stagingDirectory(id)
        defer { try? FileManager.default.removeItem(at: staging) }
        let job = try submission.write(id: id, created: created, to: staging)
        try Task.checkCancellation()
        try FileManager.default.moveItem(at: staging, to: jobDirectory(id))
        return job
    }

    func loadJobs() -> [UUID: VideoExportJob] {
        var jobs: [UUID: VideoExportJob] = [:]
        for folder in contents(of: directory) {
            let name = folder.lastPathComponent
            if name.hasPrefix(".staging-"), UUID(uuidString: String(name.dropFirst(".staging-".count))) != nil {
                try? FileManager.default.removeItem(at: folder)
            } else if UUID(uuidString: name) != nil, let job = try? VideoExportJob.read(from: folder) {
                jobs[job.id] = job
                removeTemporaryFiles(for: job.id)
            }
        }
        return jobs
    }

    func removeTemporaryFiles(for id: UUID) {
        for file in contents(of: jobDirectory(id)) {
            if Self.isPartialOutput(file) || Self.isStagedSource(file) {
                try? FileManager.default.removeItem(at: file)
            }
        }
    }

    private static func isStagedSource(_ url: URL) -> Bool {
        let name = url.lastPathComponent
        let prefix = VideoExportSource.stagingPrefix
        return name.hasPrefix(prefix) && UUID(uuidString: String(name.dropFirst(prefix.count))) != nil
    }

    static func legacyFinalizedOutput(in directory: URL) -> URL? {
        let files = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil)) ?? []
        let finalized = files.filter { file in
            guard file.pathExtension == "mp4", !isPartialOutput(file),
                  let values = try? file.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]) else {
                return false
            }
            return values.isRegularFile == true && values.isSymbolicLink != true && (values.fileSize ?? 0) > 0
        }
        return finalized.count == 1 ? finalized[0] : nil
    }

    private static func isPartialOutput(_ file: URL) -> Bool {
        let prefix = ".aeginext-"
        let stem = file.deletingPathExtension().lastPathComponent
        return file.pathExtension == "mp4" && stem.hasPrefix(prefix) &&
            UUID(uuidString: String(stem.dropFirst(prefix.count))) != nil
    }

    private func contents(of folder: URL) -> [URL] {
        (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
    }
}
