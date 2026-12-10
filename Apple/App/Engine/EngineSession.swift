import AegiNextEngine
import CoreGraphics
import Foundation

final class EngineSession: @unchecked Sendable {
    private let handle: UInt64

    init() throws {
        let version = aegnext_abi_version()
        guard version == 1 else {
            throw EngineError(message: "不支持的原生核心 ABI 版本 \(version)。")
        }
        var session: UInt64 = 0
        let status = aegnext_session_create(&session)
        guard status == 0, session != 0 else {
            throw EngineError(message: "无法建立工程会话（\(status)）。")
        }
        handle = session
    }

    deinit {
        aegnext_session_release(handle)
    }

    func open(_ bytes: Data) throws -> ProjectSnapshot {
        let snapshot = try send(bytes) { address, length, result in
            aegnext_session_open(handle, address, length, result)
        }
        return try JSONDecoder().decode(ProjectSnapshot.self, from: snapshot)
    }

    func state(library: URL) throws -> ProjectSnapshot {
        let input = try JSONEncoder().encode(EngineCommand(kind: "state", directory: library.path))
        let output = try send(input) { address, length, result in
            aegnext_session_query(handle, address, length, result)
        }
        return try JSONDecoder().decode(ProjectSnapshot.self, from: output)
    }

    func frame(seconds: Double) throws -> ProjectFrame {
        let input = try JSONEncoder().encode(EngineCommand(kind: "frame", time: MediaTimestamp(seconds: seconds)))
        let output = try send(input) { address, length, result in
            aegnext_session_query(handle, address, length, result)
        }
        return try JSONDecoder().decode(ProjectFrame.self, from: output)
    }

    func query<Request: Encodable, Result: Decodable>(_ input: Request, as type: Result.Type) throws -> Result {
        try JSONDecoder().decode(type, from: queryData(input))
    }

    func queryData(_ input: some Encodable) throws -> Data {
        try send(JSONEncoder().encode(input)) { address, length, result in
            aegnext_session_query(handle, address, length, result)
        }
    }

    func apply(_ command: some Encodable) throws -> ProjectSnapshot {
        try JSONDecoder().decode(ProjectSnapshot.self, from: request(command))
    }

    func request(_ command: some Encodable) throws -> Data {
        try send(JSONEncoder().encode(command)) { address, length, result in
            aegnext_session_command(handle, address, length, result)
        }
    }

    func save() throws -> Data {
        var result = AegiNextBuffer()
        let status = aegnext_session_save(handle, &result)
        return try receive(status, buffer: &result)
    }

    func overwriteDocument(at coordinatedURL: URL, projectURL: URL) throws -> ProjectSnapshot {
        var replacement = ProjectFileReplacement(destination: coordinatedURL)
        do {
            let state = try send(Data(projectURL.path.utf8)) { address, length, result in
                aegnext_session_overwrite_document(handle, address, length, &replacement, { context, bytes, count in
                    guard let context, let bytes else { return 1 }
                    return context.assumingMemoryBound(to: ProjectFileReplacement.self).pointee.write(bytes, count: count)
                }, result)
            }
            return try JSONDecoder().decode(ProjectSnapshot.self, from: state)
        } catch {
            throw replacement.error ?? error
        }
    }

    func commitResources(from preparation: EngineSession) throws -> ProjectSnapshot {
        var result = AegiNextBuffer()
        let status = aegnext_session_commit_resources(handle, preparation.handle, &result)
        return try JSONDecoder().decode(ProjectSnapshot.self, from: receive(status, buffer: &result))
    }

    var hasSharedRenderer: Bool { aegnext_renderer_available() == 1 }

    func render(seconds: Double, width: Int, height: Int, projectDirectory: String?, trackID: String? = nil,
                trackIDs: Set<String>? = nil, preview: Bool = false) throws -> CGImage? {
        guard hasSharedRenderer, (1...8192).contains(width), (1...8192).contains(height) else { return nil }
        var request = EngineCommand(kind: "render", trackId: trackID, time: MediaTimestamp(seconds: seconds),
                                    projectDirectory: projectDirectory)
        request.ids = trackIDs?.sorted()
        if preview {
            request.previewWidth = width
            request.previewHeight = height
        }
        return try render(request, width: width, height: height, allowsEmpty: preview)
    }

    func renderEffectScriptPreview(id: String, time: Double, width: Int, height: Int) throws -> CGImage? {
        guard (1...8192).contains(width), (1...8192).contains(height) else { return nil }
        let timestamp = MediaTimestamp(seconds: time)
        if hasSharedRenderer {
            let request = EngineCommand(kind: "effectScriptPreview", id: id, time: timestamp,
                                        previewWidth: width, previewHeight: height)
            return try render(request, width: width, height: height, allowsEmpty: true)
        }
        return try composePreview(EngineCommand(kind: "effectScriptPreviewFrame", id: id, time: timestamp), time: time)
    }

    func renderBurnInOverlay(seconds: Double, width: Int, height: Int, projectDirectory: String) throws -> CGImage? {
        let request = EngineCommand(kind: "burnInOverlay", time: MediaTimestamp(seconds: seconds), projectDirectory: projectDirectory,
                                    outputWidth: width, outputHeight: height)
        return try render(request, width: width, height: height, allowsEmpty: true)
    }

    func renderLibraryStylePreview(_ request: LibraryStylePreviewRequest) throws -> CGImage? {
        if hasSharedRenderer {
            return try render(request, width: request.previewWidth, height: request.previewHeight, allowsEmpty: true)
        }
        return try composePreview(request, time: 0)
    }

    private func composePreview(_ request: some Encodable, time: Double) throws -> CGImage? {
        let frame = try query(request, as: ProjectFrame.self)
        let cues = frame.cues.enumerated().map { index, cue in
            SubtitleOverlayFactory.make(cue: cue, stackIndex: index, playbackOffset: 0, width: frame.width,
                                        height: frame.height, applyTransform: true)
        }
        return SubtitleFrameCompositor(cues: cues).makeOverlay(
            time: time, size: CGSize(width: frame.width, height: frame.height))
    }

    private func render(_ request: some Encodable, width: Int, height: Int, allowsEmpty: Bool) throws -> CGImage? {
        var buffer = AegiNextBuffer()
        defer { aegnext_buffer_release(&buffer) }
        let status = try JSONEncoder().encode(request).withUnsafeBytes { input in
            aegnext_session_render(handle, input.bindMemory(to: UInt8.self).baseAddress, input.count, &buffer)
        }
        try check(status, buffer: buffer)
        if allowsEmpty, buffer.length == 0 { return nil }
        guard buffer.length == width * height * 4, let pixels = buffer.data,
              let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let provider = CGDataProvider(dataInfo: nil, data: pixels, size: buffer.length, releaseData: { _, data, count in
                  var owned = AegiNextBuffer(data: UnsafeMutableRawPointer(mutating: data).assumingMemoryBound(to: UInt8.self),
                                            length: count)
                  aegnext_buffer_release(&owned)
              }) else { throw EngineError(message: "无效的渲染帧。") }
        buffer = AegiNextBuffer()
        let bitmapInfo = CGBitmapInfo.byteOrder32Little.union(
            CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedFirst.rawValue)
        )
        guard let image = CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
                                  bytesPerRow: width * 4, space: colorSpace, bitmapInfo: bitmapInfo,
                                  provider: provider, decode: nil, shouldInterpolate: true, intent: .defaultIntent) else {
            throw EngineError(message: "无效的渲染帧。")
        }
        return image
    }

    private func send(
        _ bytes: Data,
        _ operation: (UnsafePointer<UInt8>?, Int, UnsafeMutablePointer<AegiNextBuffer>) -> Int32
    ) throws -> Data {
        var result = AegiNextBuffer()
        let status = bytes.withUnsafeBytes { input in
            operation(input.bindMemory(to: UInt8.self).baseAddress, input.count, &result)
        }
        return try receive(status, buffer: &result)
    }

    private func receive(_ status: Int32, buffer: inout AegiNextBuffer) throws -> Data {
        defer { aegnext_buffer_release(&buffer) }
        try check(status, buffer: buffer)
        return buffer.data.map { Data(bytes: $0, count: buffer.length) } ?? Data()
    }

    private func check(_ status: Int32, buffer: AegiNextBuffer) throws {
        guard status != 0 else { return }
        let message = buffer.data.flatMap {
            String(bytes: UnsafeBufferPointer(start: $0, count: buffer.length), encoding: .utf8)
        }
        throw EngineError(message: message ?? "核心操作失败（\(status)）。")
    }
}
