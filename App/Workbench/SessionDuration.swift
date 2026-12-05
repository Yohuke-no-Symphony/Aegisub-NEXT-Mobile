import Foundation

enum SessionDuration {
    static func format(_ value: Double) -> String {
        let display = MediaTimestamp(seconds: value).display
        return String(display.split(separator: ".").first ?? "")
    }
}
