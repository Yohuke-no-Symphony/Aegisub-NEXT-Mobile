import Foundation

struct EngineError: LocalizedError {
    let message: String

    var errorDescription: String? { message }
}
