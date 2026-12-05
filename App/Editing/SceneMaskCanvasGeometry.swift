import SwiftUI

extension SceneMask {
    var canvasTransform: CGAffineTransform {
        CGAffineTransform(a: matrix[0], b: matrix[3], c: matrix[1], d: matrix[4], tx: matrix[2], ty: matrix[5])
    }

    var path: Path {
        if let first = topLeft, let last = bottomRight {
            return Path(CGRect(x: first.x, y: first.y, width: last.x - first.x, height: last.y - first.y))
        }
        return Path { result in
            for contour in contours {
                guard let first = contour.nodes.first else { continue }
                result.move(to: first.position.point)
                for i in contour.nodes.indices {
                    let node = contour.nodes[i]
                    let next = contour.nodes[(i + 1) % contour.nodes.count]
                    result.addCurve(to: next.position.point, control1: node.position.point.offset(by: node.outHandle.point),
                                    control2: next.position.point.offset(by: next.inHandle.point))
                }
                result.closeSubpath()
            }
        }
    }

    mutating func moveCorner(_ corner: Int, by delta: CGPoint) {
        guard let first = topLeft, let last = bottomRight else { return }
        let isLeft = corner == 0 || corner == 3
        let isTop = corner == 0 || corner == 1
        let left = first.x + (isLeft ? delta.x : 0)
        let right = last.x + (isLeft ? 0 : delta.x)
        let top = first.y + (isTop ? delta.y : 0)
        let bottom = last.y + (isTop ? 0 : delta.y)
        topLeft = ScenePointValue(x: min(left, right), y: min(top, bottom))
        bottomRight = ScenePointValue(x: max(left, right), y: max(top, bottom))
    }
}

extension CGPoint {
    func offset(by delta: CGPoint) -> CGPoint { CGPoint(x: x + delta.x, y: y + delta.y) }
    func distance(from point: CGPoint) -> CGFloat { hypot(x - point.x, y - point.y) }
}

struct MaskSnapResult {
    var offset = CGPoint.zero
    var guides: [Path] = []
}

struct MaskCanvasSnapFrame {
    let toScreen: CGAffineTransform
    let toLocal: CGAffineTransform
    let xDistance: CGFloat
    let yDistance: CGFloat

    init?(_ points: [CGPoint]) {
        guard points.count == 3 else { return nil }
        let origin = points[0]
        let x = CGPoint(x: points[1].x - origin.x, y: points[1].y - origin.y)
        let y = CGPoint(x: points[2].x - origin.x, y: points[2].y - origin.y)
        let area = x.x * y.y - x.y * y.x
        guard area.isFinite, abs(area) > 1e-8 else { return nil }
        toScreen = CGAffineTransform(a: x.x, b: x.y, c: y.x, d: y.y, tx: origin.x, ty: origin.y)
        toLocal = toScreen.inverted()
        xDistance = abs(area) / hypot(y.x, y.y)
        yDistance = abs(area) / hypot(x.x, x.y)
    }

    func snap(point: CGPoint) -> MaskSnapResult {
        let local = point.applying(toLocal)
        return snap(xs: [local.x], ys: [local.y])
    }

    func snap(path: Path, translatedBy delta: CGPoint) -> MaskSnapResult {
        let bounds = path.applying(CGAffineTransform(translationX: delta.x, y: delta.y))
            .applying(toLocal).cgPath.boundingBoxOfPath
        guard !bounds.isNull else { return MaskSnapResult() }
        return snap(xs: [bounds.minX, bounds.midX, bounds.maxX], ys: [bounds.minY, bounds.midY, bounds.maxY])
    }

    private func snap(xs: [CGFloat], ys: [CGFloat]) -> MaskSnapResult {
        func nearest(_ values: [CGFloat], scale: CGFloat) -> (guide: CGFloat, offset: CGFloat)? {
            var best: (CGFloat, CGFloat)?
            for value in values {
                for guide: CGFloat in [0, 0.5, 1] {
                    let delta = guide - value
                    guard abs(delta) * scale <= 8 else { continue }
                    if let best, abs(delta) >= abs(best.1) { continue }
                    best = (guide, delta)
                }
            }
            return best
        }
        var x = nearest(xs, scale: xDistance)
        var y = nearest(ys, scale: yDistance)
        var result = MaskSnapResult()
        if let dx = x?.offset, let dy = y?.offset {
            let both = CGPoint(x: toScreen.a * dx + toScreen.c * dy, y: toScreen.b * dx + toScreen.d * dy)
            if hypot(both.x, both.y) <= 8 * sqrt(2.0) {
                result.offset = both
            } else if abs(dx) * xDistance <= abs(dy) * yDistance {
                y = nil
            } else {
                x = nil
            }
        }
        func guide(_ p1: CGPoint, _ p2: CGPoint) -> Path {
            Path { path in
                path.move(to: p1.applying(toScreen))
                path.addLine(to: p2.applying(toScreen))
            }
        }
        if let x {
            result.guides.append(guide(CGPoint(x: x.guide, y: 0), CGPoint(x: x.guide, y: 1)))
            if y == nil {
                let length = toLocal.a * toLocal.a + toLocal.c * toLocal.c
                result.offset = CGPoint(x: x.offset * toLocal.a / length, y: x.offset * toLocal.c / length)
            }
        }
        if let y {
            result.guides.append(guide(CGPoint(x: 0, y: y.guide), CGPoint(x: 1, y: y.guide)))
            if x == nil {
                let length = toLocal.b * toLocal.b + toLocal.d * toLocal.d
                result.offset = CGPoint(x: y.offset * toLocal.b / length, y: y.offset * toLocal.d / length)
            }
        }
        return result
    }
}

enum MaskHandlePlacement {
    static func offset(at center: CGPoint, in rect: CGRect, incoming: Bool, avoiding occupied: [CGPoint]) -> CGPoint {
        let s: CGFloat = incoming ? -1 : 1
        let offsets = [CGPoint(x: 16 * s, y: 16 * s), CGPoint(x: 23 * s, y: 0), CGPoint(x: 0, y: 23 * s),
                       CGPoint(x: -16 * s, y: 16 * s), CGPoint(x: 16 * s, y: -16 * s),
                       CGPoint(x: -23 * s, y: 0), CGPoint(x: 0, y: -23 * s), CGPoint(x: -16 * s, y: -16 * s)]
        let visible = rect.insetBy(dx: 4, dy: 4)
        let candidates = [CGFloat(1), 1.6].flatMap { reach in
            offsets.map { delta in
                let point = center.offset(by: CGPoint(x: delta.x * reach, y: delta.y * reach))
                return CGPoint(x: min(max(point.x, visible.minX), visible.maxX),
                               y: min(max(point.y, visible.minY), visible.maxY))
            }
        }
        func clearance(_ point: CGPoint) -> CGFloat {
            occupied.reduce(point.distance(from: center)) { min($0, point.distance(from: $1)) }
        }
        let best = candidates.first { clearance($0) >= 19 }
            ?? candidates.max { clearance($0) < clearance($1) } ?? center
        return CGPoint(x: best.x - center.x, y: best.y - center.y)
    }
}
