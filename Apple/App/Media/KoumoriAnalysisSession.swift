import AegiNextEngine
import Darwin
import Foundation

final class KoumoriAnalysisSession: Sendable {
    let handle: UInt64

    init() throws {
        let environment = ProcessInfo.processInfo.environment
        let backend: Int32 = switch environment["AEGINEXT_KOUMORI_BACKEND"] {
        case "cpu": 1
        case "coreml": 2
        case "coreml-gpu": 5
        case "coreml-native": 6
        default: 0
        }
        let cache = try FileManager.default.url(for: .cachesDirectory, in: .userDomainMask,
                                                appropriateFor: nil, create: true)
        let variants = Bundle.main.resourceURL?.appending(path: "Models/Koumori/Variants")
        let diagnostics: Int32 = environment["AEGINEXT_KOUMORI_DIAGNOSTICS"] == "1" ? 1 : 0
        let strict: Int32 = environment["AEGINEXT_KOUMORI_STRICT_OFFLOAD"] == "1" ? 1 : 0
        var created: UInt64 = 0
        let status = aegnext_koumori_session_create(backend, cache.path, variants?.path, Self.deviceIdentity,
                                                   diagnostics, strict, KoumoriNativeCoreMLEncoder.create,
                                                   KoumoriNativeCoreMLEncoder.encode, KoumoriNativeCoreMLEncoder.release, &created)
        guard status == 0, created != 0 else {
            throw EngineError(message: "无法建立 Koumori 分析会话。")
        }
        handle = created
    }

    private static var deviceIdentity: String? {
        guard let machine = systemValue("hw.machine"), let build = systemValue("kern.osversion") else { return nil }
        return "\(machine)|\(build)"
    }

    private static func systemValue(_ name: String) -> String? {
        var size = 0
        guard sysctlbyname(name, nil, &size, nil, 0) == 0, size > 0 else { return nil }
        var bytes = [CChar](repeating: 0, count: size)
        guard sysctlbyname(name, &bytes, &size, nil, 0) == 0 else { return nil }
        return String(decoding: bytes.prefix { $0 != 0 }.map { UInt8(bitPattern: $0) }, as: UTF8.self)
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
