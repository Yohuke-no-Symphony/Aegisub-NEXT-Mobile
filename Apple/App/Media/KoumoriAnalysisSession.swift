import AegiNextEngine
import Foundation

final class KoumoriAnalysisSession: Sendable {
    let handle: UInt64

    init() throws {
        let environment = ProcessInfo.processInfo.environment
        let backend: Int32 = switch environment["AEGINEXT_KOUMORI_BACKEND"] {
        case "cpu": 1
        case "coreml": 2
        case "coreml-gpu": 5
        default: 0
        }
        let cache = try FileManager.default.url(for: .cachesDirectory, in: .userDomainMask,
                                                appropriateFor: nil, create: true)
        let variants = Bundle.main.resourceURL?.appending(path: "Models/Koumori/Variants")
        let diagnostics: Int32 = environment["AEGINEXT_KOUMORI_DIAGNOSTICS"] == "1" ? 1 : 0
        let strict: Int32 = environment["AEGINEXT_KOUMORI_STRICT_OFFLOAD"] == "1" ? 1 : 0
        var created: UInt64 = 0
        let status = aegnext_koumori_session_create(backend, cache.path, variants?.path, diagnostics, strict, &created)
        guard status == 0, created != 0 else {
            throw EngineError(message: "无法建立 Koumori 分析会话。")
        }
        handle = created
    }

    deinit {
        let ownedHandle = handle
        Task.detached(priority: .utility) { aegnext_koumori_session_release(ownedHandle) }
    }

    func releaseIdle() {
        Task.detached(priority: .utility) { [self] in
            aegnext_koumori_session_release_idle(handle)
        }
    }
}
