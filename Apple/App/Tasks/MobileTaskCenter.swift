import BackgroundTasks
import Foundation
import Observation
import UIKit

@MainActor
@Observable
final class MobileTaskCenter {
    typealias Reporter = @Sendable (Double) -> Void
    typealias Operation = @MainActor (URL, @escaping Reporter) async throws -> URL?

    static let shared = MobileTaskCenter(directory: URL.applicationSupportDirectory.appending(path: "AegiNextTasks"))

    private(set) var entries: [MobileTask]
    private let storage: VideoExportStorage
    private let permitsBackgroundProcessing: Bool
    private var jobs: [UUID: VideoExportJob]
    @ObservationIgnored private var operations: [UUID: Operation] = [:]
    @ObservationIgnored private var preparations: [UUID: Task<Void, Never>] = [:]
    @ObservationIgnored private var running: [UUID: Task<Void, Never>] = [:]
    @ObservationIgnored private var backgroundIdentifiers: [UUID: String] = [:]
    @ObservationIgnored private var systemTasks: [UUID: BGContinuedProcessingTask] = [:]
    @ObservationIgnored private var expired: Set<UUID> = []

    init(directory: URL, permitsBackgroundProcessing: Bool = true) {
        let storage = VideoExportStorage(directory: directory)
        self.storage = storage
        self.permitsBackgroundProcessing = permitsBackgroundProcessing
        let jobs = storage.loadJobs()
        self.jobs = jobs
        let saved = (try? JSONDecoder().decode([MobileTask].self, from: Data(contentsOf: storage.historyURL))) ?? []
        for entry in saved where entry.kind == .videoExport && jobs[entry.id] == nil {
            storage.removeTemporaryFiles(for: entry.id)
        }
        var entries = saved
        let known = Set(saved.map(\.id))
        // A process can exit after the atomic job directory move and before the history write.
        entries.append(contentsOf: jobs.values.filter { !known.contains($0.id) }.map { job in
            MobileTask(id: job.id, kind: .videoExport, resource: job.resource, title: job.title, started: job.created)
        })
        self.entries = entries.map { entry in
            Self.recovered(entry, job: jobs[entry.id], directory: storage.jobDirectory(entry.id))
        }.sorted { $0.started > $1.started }
        persist()
    }

    var activeCount: Int { entries.filter { $0.state.isActive }.count }
    func entry(_ id: UUID) -> MobileTask? { entries.first { $0.id == id } }

    func submitVideo(_ submission: VideoExportPreparation) -> UUID {
        if let existing = active(kind: .videoExport, resource: submission.resource) { return existing }
        let id = UUID()
        let created = Date()
        entries.insert(MobileTask(id: id, kind: .videoExport, resource: submission.resource,
                                  title: submission.title, started: created, state: .preparing), at: 0)
        persist()
        let storage = storage
        let preparation = Task.detached(priority: .userInitiated) {
            try storage.prepare(submission, id: id, created: created)
        }
        preparations[id] = Task { [weak self] in
            do {
                let job = try await withTaskCancellationHandler {
                    try await preparation.value
                } onCancel: {
                    preparation.cancel()
                }
                guard let self, let index = index(for: id) else { return }
                preparations[id] = nil
                jobs[id] = job
                if Task.isCancelled {
                    finish(id, result: .failure(CancellationError()))
                } else {
                    entries[index].state = .queued
                    persist()
                    pump()
                }
            } catch {
                self?.finish(id, result: .failure(error))
            }
        }
        return id
    }

    @discardableResult
    func submit(kind: MobileTask.Kind, resource: String, title: String, operation: @escaping Operation) -> UUID {
        if let existing = active(kind: kind, resource: resource) { return existing }
        let id = UUID()
        entries.insert(MobileTask(id: id, kind: kind, resource: resource, title: title, started: .now), at: 0)
        operations[id] = operation
        persist()
        pump()
        return id
    }

    @discardableResult
    func retry(_ id: UUID) -> UUID? {
        guard canRetry(id), let index = index(for: id) else { return nil }
        let entry = entries[index]
        if let existing = active(kind: entry.kind, resource: entry.resource) { return existing }
        if jobs[id] != nil {
            storage.removeTemporaryFiles(for: id)
            entries[index].state = .queued
            entries[index].progress = 0
            entries[index].detail = nil
            entries[index].isBackgroundScheduled = false
            persist()
            pump()
            return id
        }
        guard let operation = operations[id] else { return nil }
        return submit(kind: entry.kind, resource: entry.resource, title: entry.title, operation: operation)
    }

    func canRetry(_ id: UUID) -> Bool {
        guard let entry = entry(id) else { return false }
        return !entry.state.isActive && entry.state != .completed && entry.state != .needsMedia &&
            (jobs[id] != nil || operations[id] != nil)
    }

    func canAuthorize(_ id: UUID) -> Bool {
        entry(id)?.state == .needsMedia && jobs[id] != nil
    }

    @discardableResult
    func authorizeMedia(_ id: UUID, url: URL) async throws -> UUID? {
        guard canAuthorize(id), var job = jobs[id] else { return nil }
        let source = job.source
        let inspection = Task.detached(priority: .userInitiated) { try source.replacingURL(url) }
        let verified = try await withTaskCancellationHandler {
            try await inspection.value
        } onCancel: {
            inspection.cancel()
        }
        try Task.checkCancellation()
        guard let index = index(for: id), canAuthorize(id) else { return nil }
        job.source = verified
        try job.write(to: storage.jobDirectory(id))
        jobs[id] = job
        entries[index].state = .interrupted
        entries[index].detail = nil
        persist()
        return retry(id)
    }

    func cancel(_ id: UUID) {
        guard let index = index(for: id), entries[index].state.isActive else { return }
        if let task = running[id] ?? preparations[id] {
            entries[index].state = .cancelling
            task.cancel()
        } else {
            finish(id, result: .failure(CancellationError()))
        }
        persist()
    }

    func remove(_ id: UUID) {
        guard let entry = entry(id), !entry.state.isActive else { return }
        entries.removeAll { $0.id == id }
        operations[id] = nil
        jobs[id] = nil
        try? FileManager.default.removeItem(at: storage.jobDirectory(id))
        persist()
    }

    func output(for id: UUID) -> URL? {
        guard let entry = entry(id), entry.state == .completed,
              let filename = entry.outputFilename, !filename.isEmpty, !filename.contains("/"),
              filename != ".", filename != ".." else { return nil }
        let output = storage.jobDirectory(id).appending(path: filename)
        return FileManager.default.fileExists(atPath: output.path) ? output : nil
    }

    func resumeQueued() {
        pump()
    }

    private func active(kind: MobileTask.Kind, resource: String) -> UUID? {
        entries.first { $0.kind == kind && $0.resource == resource && $0.state.isActive }?.id
    }

    private func index(for id: UUID) -> Int? {
        entries.firstIndex { $0.id == id }
    }

    private func pump() {
        let pending = entries.reversed().filter { $0.state == .queued }
        var kinds = Set(entries.filter { running[$0.id] != nil }.map(\.kind))
        for entry in pending {
            if entry.kind == .videoExport && permitsBackgroundProcessing && UIApplication.shared.applicationState == .background {
                continue
            }
            guard !kinds.contains(entry.kind), let index = index(for: entry.id) else { continue }
            let id = entry.id
            let job = jobs[id]
            let operation: Operation
            if let job {
                operation = { destination, progress in try await job.run(in: destination, progress: progress) }
            } else if let existing = operations[id] {
                operation = existing
            } else {
                continue
            }
            kinds.insert(entry.kind)
            entries[index].state = .running
            if entry.kind == .videoExport && permitsBackgroundProcessing { requestBackground(id, title: entry.title) }
            running[id] = Task { [weak self] in
                guard let self else { return }
                do {
                    let destination = storage.jobDirectory(id)
                    try Task.checkCancellation()
                    if entry.kind == .videoExport && job == nil {
                        try FileManager.default.createDirectory(at: destination, withIntermediateDirectories: true)
                    }
                    let output = try await operation(destination) { [weak self] value in
                        Task { @MainActor in self?.updateProgress(id, value) }
                    }
                    if job == nil { try Task.checkCancellation() }
                    finish(id, result: .success(output))
                } catch {
                    finish(id, result: .failure(error))
                }
            }
        }
        persist()
    }

    func reportDetail(_ id: UUID, _ detail: String) {
        guard let index = index(for: id), entries[index].state == .running || entries[index].state == .completed else { return }
        entries[index].detail = detail
        if entries[index].state == .completed { persist() }
    }

    private func updateProgress(_ id: UUID, _ progress: Double) {
        guard progress.isFinite, let index = index(for: id), entries[index].state == .running else { return }
        entries[index].progress = min(1, max(entries[index].progress, progress))
        systemTasks[id]?.progress.completedUnitCount = Int64(entries[index].progress * 1000)
    }

    private func finish(_ id: UUID, result: Result<URL?, Error>) {
        guard let index = index(for: id) else { return }
        preparations[id] = nil
        running[id] = nil
        let systemStopped = expired.remove(id) != nil
        let finalized = jobs[id]?.finalizedOutput(in: storage.jobDirectory(id))
        let settledResult = finalized.map { Result<URL?, Error>.success($0) } ?? result
        switch settledResult {
        case .success(let url):
            entries[index].state = .completed
            entries[index].progress = 1
            if entries[index].kind == .videoExport { entries[index].detail = nil }
            entries[index].outputFilename = url?.lastPathComponent
            operations[id] = nil
        case .failure(let error):
            if jobs[id] != nil {
                storage.removeTemporaryFiles(for: id)
            } else {
                try? FileManager.default.removeItem(at: storage.jobDirectory(id))
            }
            if systemStopped {
                entries[index].state = .interrupted
                entries[index].detail = String(localized: "系统停止了后台压制，可从头重试。")
            } else if error is CancellationError || entries[index].state == .cancelling {
                entries[index].state = .cancelled
                entries[index].detail = nil
            } else if error is VideoExportSource.Failure, jobs[id] != nil {
                entries[index].state = .needsMedia
                entries[index].detail = error.localizedDescription
            } else {
                entries[index].state = .failed
                entries[index].detail = [entries[index].detail, error.localizedDescription].compactMap { $0 }.joined(separator: " · ")
            }
            if entries[index].kind != .videoExport { operations[id] = nil }
        }
        entries[index].isBackgroundScheduled = false
        let identifier = backgroundIdentifiers.removeValue(forKey: id)
        if let background = systemTasks.removeValue(forKey: id) {
            background.expirationHandler = nil
            if entries[index].state == .completed { background.progress.completedUnitCount = 1000 }
            background.setTaskCompleted(success: entries[index].state == .completed)
        } else if let identifier {
            BGTaskScheduler.shared.cancel(taskRequestWithIdentifier: identifier)
        }
        prune()
        pump()
    }

    private func requestBackground(_ id: UUID, title: String) {
        guard let bundleID = Bundle.main.bundleIdentifier, let index = index(for: id) else { return }
        let identifier = "\(bundleID).export.\(UUID().uuidString)"
        let scheduler = BGTaskScheduler.shared
        let registered = scheduler.register(forTaskWithIdentifier: identifier, using: .main) { [weak self] task in
            MainActor.assumeIsolated {
                guard let self, let background = task as? BGContinuedProcessingTask else {
                    task.setTaskCompleted(success: false)
                    return
                }
                self.attach(background, id: id, identifier: identifier)
            }
        }
        let unavailable = String(localized: "系统当前未批准后台运行，压制将在 App 内继续。")
        guard registered else {
            entries[index].detail = unavailable
            return
        }
        let request = BGContinuedProcessingTaskRequest(identifier: identifier, title: String(localized: "AegiNext 视频压制"), subtitle: title)
        request.strategy = .fail
        do {
            try scheduler.submit(request)
            backgroundIdentifiers[id] = identifier
            entries[index].isBackgroundScheduled = true
        } catch {
            entries[index].detail = unavailable
        }
    }

    private func attach(_ task: BGContinuedProcessingTask, id: UUID, identifier: String) {
        guard backgroundIdentifiers[id] == identifier, let entry = entry(id), entry.state.isActive else {
            task.setTaskCompleted(success: entry(id)?.state == .completed)
            return
        }
        systemTasks[id] = task
        task.progress.totalUnitCount = 1000
        task.progress.completedUnitCount = Int64(entry.progress * 1000)
        task.expirationHandler = { [weak self] in
            Task { @MainActor in
                guard let self, self.backgroundIdentifiers[id] == identifier, self.systemTasks[id] != nil else { return }
                self.expired.insert(id)
                self.cancel(id)
            }
        }
    }

    private static func recovered(_ entry: MobileTask, job: VideoExportJob?, directory: URL) -> MobileTask {
        var recovered = entry
        recovered.isBackgroundScheduled = false
        let output = job == nil ? VideoExportStorage.legacyFinalizedOutput(in: directory) : job?.finalizedOutput(in: directory)
        if let output {
            recovered.state = .completed
            recovered.progress = 1
            recovered.detail = nil
            recovered.outputFilename = output.lastPathComponent
        } else if entry.state.isActive {
            recovered.state = .interrupted
            if job == nil {
                recovered.detail = entry.kind == .videoExport ? String(localized: "App 退出前未完成，请重新发起压制。")
                    : String(localized: "App 退出前分析中断，请重新发起分析。")
                if !FileManager.default.fileExists(atPath: VideoExportJob.manifestURL(in: directory).path) {
                    try? FileManager.default.removeItem(at: directory)
                }
            } else {
                recovered.detail = String(localized: "App 退出前压制中断，可从头重试。")
            }
        }
        return recovered
    }

    private func persist() {
        do {
            try FileManager.default.createDirectory(at: storage.directory, withIntermediateDirectories: true)
            let durable = entries.filter { $0.kind == .videoExport }
            try JSONEncoder().encode(durable).write(to: storage.historyURL,
                                                    options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        } catch {
            NSLog("AegiNext task history: %@", error.localizedDescription)
        }
    }

    private func prune() {
        let stale = entries.filter { !$0.state.isActive && $0.outputFilename == nil && jobs[$0.id] == nil }.dropFirst(20)
        for entry in stale { remove(entry.id) }
    }
}
