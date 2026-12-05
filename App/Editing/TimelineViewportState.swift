import CoreGraphics
import Foundation

struct TimelineViewportState {
    static let minimumScale: CGFloat = 1 / 60
    static let maximumScale: CGFloat = 48_000
    var scale: CGFloat = 45
    var horizontal: CGFloat = 0
    var vertical: CGFloat = 0

    func time(at contentX: CGFloat) -> Double {
        Double((horizontal + contentX) / scale)
    }

    func x(for time: Double) -> CGFloat {
        time * scale - horizontal
    }

    mutating func zoom(to requested: CGFloat, anchoredAt time: Double, x: CGFloat) {
        scale = min(Self.maximumScale, max(Self.minimumScale, requested))
        horizontal = time * scale - x
    }

    mutating func clamp(duration: Double, width: CGFloat, contentHeight: CGFloat, height: CGFloat) {
        horizontal = min(max(0, CGFloat(duration) * scale - width), max(0, horizontal))
        vertical = min(max(0, contentHeight - height), max(0, vertical))
    }

    var rulerInterval: Double {
        let minimum = 64 / Double(scale)
        let decade = pow(10, floor(log10(minimum)))
        let increments = [1.0, 2, 5, 10]
        return (increments.first(where: { $0 * decade >= minimum }) ?? 10) * decade
    }

    static func snapped<Point>(_ time: Double, to points: [Point], tolerance: Double,
                               seconds: (Point) -> Double) -> Point? {
        var low = 0
        var high = points.count
        while low < high {
            let middle = (low + high) / 2
            if seconds(points[middle]) < time {
                low = middle + 1
            } else {
                high = middle
            }
        }
        return [low - 1, low].filter(points.indices.contains).map { points[$0] }
            .filter { abs(seconds($0) - time) <= tolerance }
            .min { abs(seconds($0) - time) < abs(seconds($1) - time) }
    }
}
