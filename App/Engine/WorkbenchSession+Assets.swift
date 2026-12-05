import Foundation

extension WorkbenchSession {
    func mergeProjects(_ urls: [URL], folderGrants: [URL]) async throws {
        guard !urls.isEmpty else { throw CocoaError(.fileReadUnknown) }
        let paths = urls.map { $0.standardizedFileURL.resolvingSymlinksInPath().path }
        guard Set(paths).count == paths.count, !urls.contains(where: matchesOpenProject) else {
            throw EngineError(message: "不能合并当前工程或重复来源。")
        }
        try await prepareResourceEdit("prepareProjectMerge", urls: urls, folderGrants: folderGrants)
    }

    func importImages(_ urls: [URL], folder: String?, copy: Bool) async throws {
        try await prepareResourceEdit("prepareImageImport", urls: urls, folderGrants: [], folder: folder, copy: copy)
    }

    func relinkImage(_ image: String, to url: URL) async throws {
        try await prepareResourceEdit("prepareImageRelink", urls: [url], folderGrants: [], asset: image)
    }

    private func prepareResourceEdit(_ kind: String, urls: [URL], folderGrants: [URL], folder: String? = nil,
                                     asset: String? = nil, copy: Bool? = nil) async throws {
        guard !isSavingProject, let destination = projectDirectoryURL ?? draftResourceDirectory else { throw CocoaError(.fileWriteNoPermission) }
        let project = try bytes()
        let source = try engine()
        let target = projectURL
        let revision = previewRevision
        let generation = resourceEditGeneration
        let targetAccess = projectDirectoryAccessURL
        let request = ResourceEditRequest(kind: kind, files: urls.map(\.path), projectDirectory: destination.path,
                                          targetPath: target?.path, folderId: folder, assetId: asset, copy: copy)
        let work = Task.detached(priority: .userInitiated) { () throws -> (EngineSession, PreparedResourceResult) in
            let scopes = (urls + folderGrants + [targetAccess].compactMap { $0 }).map(ScopedFileAccess.init)
            defer { withExtendedLifetime(scopes) {} }
            try Task.checkCancellation()
            let preparation = try EngineSession()
            _ = try preparation.open(project)
            var coordinationError: NSError?
            var report: Result<PreparedResourceResult, Error>?
            let folders = Set(folderGrants.map { $0.standardizedFileURL })
            NSFileCoordinator().prepare(forReadingItemsAt: Array(Set(urls).union(folders)), options: [],
                                        writingItemsAt: [], options: [], error: &coordinationError) { done in
                defer { done() }
                report = Result { try preparation.query(request, as: PreparedResourceResult.self) }
            }
            if let coordinationError { throw coordinationError }
            try Task.checkCancellation()
            guard let report else { throw CocoaError(.fileReadUnknown) }
            return (preparation, try report.get())
        }
        let (preparation, result) = try await withTaskCancellationHandler { try await work.value } onCancel: { work.cancel() }
        try await commitResourcePreparation(preparation, target: source, revision: revision, generation: generation,
                                            destination: destination, access: targetAccess)
        guard let snapshot else { return }
        imageGrants.remember(images: snapshot.assetLibrary?.images ?? [], directory: destination, project: snapshot.id,
                             files: urls, folders: folderGrants, defaults: defaults)
        imageGrants.restore(snapshot: snapshot, directory: destination, defaults: defaults)
        if let layer = result.selectedLayer, let clip = sceneClip(id: layer) { selectSceneClip(clip) }
    }

    func placeImage(_ item: ProjectAssetItem) {
        guard let directory = projectDirectoryURL ?? draftResourceDirectory else { return }
        let layer = UUID().uuidString.lowercased()
        if performSceneRequest(AssetLibraryCommand(action: "place", id: item.id, trackId: trackID, layerId: layer,
                                                   time: .init(seconds: max(0, projectTime)), projectDirectory: directory.path)),
           let clip = sceneClip(id: layer) { selectSceneClip(clip, seekToStart: false) }
    }
}
