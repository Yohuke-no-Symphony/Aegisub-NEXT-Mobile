import AegiNextEngine
import CoreML
import Foundation
import OSLog

final class KoumoriNativeCoreMLEncoder {
    private static let logger = Logger(subsystem: "com.yosymph.aeginext.mobile", category: "Koumori")
    private static let melShape = [1, 80, 3000]
    private static let hiddenShape = [1, 1500, 768]
    private let model: MLModel

    private init(directory: String, diagnostics: Bool) throws {
        let configuration = MLModelConfiguration()
        configuration.computeUnits = .cpuAndNeuralEngine
        model = try MLModel(contentsOf: URL(fileURLWithPath: directory, isDirectory: true), configuration: configuration)
        let description = model.modelDescription
        guard Self.matches(description.inputDescriptionsByName["mel"], shape: Self.melShape),
              Self.matches(description.outputDescriptionsByName["hidden"], shape: Self.hiddenShape) else {
            throw EngineError(message: "The native Core ML encoder has incompatible Float32 inputs or outputs.")
        }
        if diagnostics {
            Self.logger.info("Loaded verified native Core ML encoder for CPU and Neural Engine execution")
        }
    }

    private static func matches(_ description: MLFeatureDescription?, shape: [Int]) -> Bool {
        guard let constraint = description?.multiArrayConstraint else { return false }
        return constraint.dataType == .float32 && constraint.shape.map(\.intValue) == shape
    }

    private func predict(mel: UnsafePointer<Float>, hidden: UnsafeMutablePointer<Float>) throws {
        try autoreleasepool {
            let input = try MLMultiArray(shape: Self.melShape.map(NSNumber.init(value:)), dataType: .float32)
            input.dataPointer.copyMemory(from: UnsafeRawPointer(mel), byteCount: input.count * MemoryLayout<Float>.stride)
            let provider = try MLDictionaryFeatureProvider(dictionary: ["mel": MLFeatureValue(multiArray: input)])
            let prediction = try model.prediction(from: provider)
            guard let output = prediction.featureValue(for: "hidden")?.multiArrayValue,
                  output.dataType == .float32, output.shape.map(\.intValue) == Self.hiddenShape else {
                throw EngineError(message: "The native Core ML encoder returned an incompatible tensor.")
            }
            let strides = output.strides.map(\.intValue)
            let values = output.dataPointer.assumingMemoryBound(to: Float.self)
            if strides[1] == 768 && strides[2] == 1 {
                hidden.update(from: values, count: output.count)
            } else {
                for frame in 0..<1500 {
                    for feature in 0..<768 {
                        hidden[frame * 768 + feature] = values[frame * strides[1] + feature * strides[2]]
                    }
                }
            }
        }
    }

    static let create: AegiNextKoumoriEncoderCreate = { directory, diagnostics, handle, error, capacity in
        guard let directory, let handle else { return 1 }
        handle.pointee = nil
        do {
            let encoder = try KoumoriNativeCoreMLEncoder(directory: String(cString: directory), diagnostics: diagnostics != 0)
            handle.pointee = Unmanaged.passRetained(encoder).toOpaque()
            return 0
        } catch let failure {
            writeError(failure, to: error, capacity: capacity)
            return 1
        }
    }

    static let encode: AegiNextKoumoriEncoderEncode = { handle, mel, melCount, hidden, hiddenCount, error, capacity in
        guard let handle, let mel, let hidden, melCount == 80 * 3000, hiddenCount == 1500 * 768 else { return 1 }
        do {
            try Unmanaged<KoumoriNativeCoreMLEncoder>.fromOpaque(handle).takeUnretainedValue().predict(mel: mel, hidden: hidden)
            return 0
        } catch let failure {
            writeError(failure, to: error, capacity: capacity)
            return 1
        }
    }

    static let release: AegiNextKoumoriEncoderRelease = { handle in
        if let handle { Unmanaged<KoumoriNativeCoreMLEncoder>.fromOpaque(handle).release() }
    }

    private static func writeError(_ failure: Error, to buffer: UnsafeMutablePointer<CChar>?, capacity: Int) {
        let message = failure.localizedDescription
        logger.error("Native Core ML encoder: \(message, privacy: .public)")
        guard let buffer, capacity > 0 else { return }
        let bytes = message.utf8.prefix(capacity - 1)
        for (index, byte) in bytes.enumerated() { buffer[index] = CChar(bitPattern: byte) }
        buffer[bytes.count] = 0
    }
}
