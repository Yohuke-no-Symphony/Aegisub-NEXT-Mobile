import AegiNextEngine
import Darwin
import Foundation

final class KoumoriAnalysisSession: Sendable {
    let handle: UInt64
    let model: URL
    private let device: String

    var matchesPreferences: Bool {
        device == Self.preference && model == (try? Self.modelURL())
    }

    static var preference: String {
        ProcessInfo.processInfo.environment["AEGINEXT_KOUMORI_BACKEND"] ??
            UserDefaults.standard.string(forKey: "speech.koumori") ?? "auto"
    }

    private static func modelURL() throws -> URL {
        if UserDefaults.standard.bool(forKey: "speech.imported") {
            let selector = MobileSpeech.root.appending(path: "models/koumori/active")
            let path = try String(contentsOf: selector, encoding: .utf8)
            return selector.deletingLastPathComponent().appending(path: (path as NSString).lastPathComponent)
        }
        guard let resources = Bundle.main.resourceURL else { throw CocoaError(.fileNoSuchFile) }
        return resources.appending(path: "Models/Koumori")
    }

    init() throws {
        let environment = ProcessInfo.processInfo.environment
        device = Self.preference
        model = try Self.modelURL()
        let backend: Int32 = switch device {
        case "cpu": 1
        case "coreml": 2
        case "gpu", "coreml-gpu": 5
        case "coreml-native": 6
        case "auto": 0
        default: throw EngineError(message: String(localized: "不支持的计算设备。"))
        }
        let cache = try FileManager.default.url(for: .cachesDirectory, in: .userDomainMask,
                                                appropriateFor: nil, create: true)
        let variants = model.appending(path: "Variants")
        let diagnostics: Int32 = environment["AEGINEXT_KOUMORI_DIAGNOSTICS"] == "1" ? 1 : 0
        let strict: Int32 = environment["AEGINEXT_KOUMORI_STRICT_OFFLOAD"] == "1" || [2, 5].contains(backend) ? 1 : 0
        var created: UInt64 = 0
        let status = aegnext_koumori_session_create(backend, cache.path, variants.path, Self.deviceIdentity,
                                                   diagnostics, strict, KoumoriNativeCoreMLEncoder.create,
                                                   KoumoriNativeCoreMLEncoder.encode, KoumoriNativeCoreMLEncoder.release, &created)
        guard status == 0, created != 0 else {
            throw EngineError(message: String(localized: "无法建立 Koumori 分析会话。"))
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
