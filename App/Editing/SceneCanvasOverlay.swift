import SwiftUI

struct SceneCanvasOverlay: View {
    let session: WorkbenchSession
    let projectSize: CGSize
    let displaySize: CGSize
    @State private var geometry: SceneGeometry?
    @State private var contour: [CGPoint] = []
    @State private var gestureStart: CGPoint?
    @State private var gesturePoint: CGPoint?
    @State private var target: DragTarget?

    var body: some View {
        GeometryReader { proxy in
            let space = canvasRect(in: proxy.size)
            if session.sceneTool != .inactive && space.width > 0 && space.height > 0 {
                Canvas { context, _ in
                    draw(context, in: space)
                }
                .contentShape(Path(space))
                .gesture(DragGesture(minimumDistance: 0)
                    .onChanged { changed($0, in: space) }
                    .onEnded { ended($0, in: space) })
                .accessibilityHidden(true)
                controls
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
                    .padding(6)
            }
        }
        .allowsHitTesting(session.sceneTool != .inactive)
        .task(id: refreshKey) { refresh() }
        .onChange(of: session.sceneTool) { _, tool in
            resetGesture()
            contour = []
            if tool != .inactive && session.media.isPlaying { session.media.pause() }
        }
        .onChange(of: session.selectedSceneLayerID) { _, _ in resetGesture(); contour = [] }
    }

    private var refreshKey: String {
        let time = session.media.isPlaying ? 0 : session.projectTime
        return "\(session.sceneTool):\(session.previewRevision):\(session.selectedSceneLayerID ?? ""):\(session.sceneRangeID ?? ""):\(time)"
    }

    private var controls: some View {
        HStack(spacing: 8) {
            if session.sceneTool == .rectangleMask {
                Text("拖动绘制矩形蒙版").font(.caption)
            } else if isContourTool {
                Text("点按添加节点").font(.caption)
                Button("闭合", systemImage: "checkmark") { commitContour() }
                    .disabled(contour.count < 3)
                Button("撤回", systemImage: "arrow.uturn.backward") { if !contour.isEmpty { contour.removeLast() } }
                    .disabled(contour.isEmpty)
            }
            Button("退出画布编辑", systemImage: "xmark") { session.sceneTool = .inactive }
                .labelStyle(.iconOnly)
        }
        .buttonStyle(.bordered)
        .font(.caption)
        .padding(4)
        .background(.regularMaterial, in: .rect(cornerRadius: 8))
    }

    private var isContourTool: Bool {
        [.vectorMask, .addContour, .addHole].contains(session.sceneTool)
    }

    private func canvasRect(in host: CGSize) -> CGRect {
        guard displaySize.width > 0, displaySize.height > 0 else { return .zero }
        let scale = min(host.width / displaySize.width, host.height / displaySize.height)
        let width = displaySize.width * scale
        let height = displaySize.height * scale
        return CGRect(x: (host.width - width) / 2, y: (host.height - height) / 2, width: width, height: height)
    }

    private func refresh() {
        guard session.sceneTool != .inactive else { geometry = nil; return }
        do { geometry = try session.sceneGeometry() } catch { session.show(error) }
    }

    private func changed(_ gesture: DragGesture.Value, in rect: CGRect) {
        guard projectSize.width > 0, projectSize.height > 0, rect.contains(gesture.startLocation) else { return }
        if gestureStart == nil {
            gestureStart = gesture.startLocation
            if session.sceneTool == .select { target = dragTarget(at: gesture.startLocation, in: rect) }
        }
        gesturePoint = gesture.location
    }

    private func ended(_ gesture: DragGesture.Value, in rect: CGRect) {
        defer { resetGesture() }
        guard let origin = gestureStart else { return }
        let location = gesture.location
        let movement = hypot(location.x - origin.x, location.y - origin.y)
        let from = world(origin, in: rect)
        let to = world(location, in: rect)
        if session.sceneTool == .rectangleMask, movement > 3 {
            if session.sceneEdit(SceneCommand(kind: "sceneCreateMask", time: MediaTimestamp(seconds: session.projectTime),
                                              shape: "RECTANGLE", points: [.init(from), .init(to)])) {
                session.sceneTool = .select
            }
        } else if isContourTool, movement < 8 {
            contour.append(to)
        } else if session.sceneTool == .select {
            if movement > 3, let target {
                applyDrag(target, from: from, to: to)
            } else if movement <= 3 {
                hitTest(from)
            }
        }
    }

    private func commitContour() {
        let command = SceneCommand(kind: "sceneCreateMask", time: MediaTimestamp(seconds: session.projectTime), shape: "VECTOR",
                                   append: session.sceneTool != .vectorMask, hole: session.sceneTool == .addHole,
                                   points: contour.map(ScenePointValue.init))
        if session.sceneEdit(command) {
            session.sceneTool = .select
        }
    }

    private func hitTest(_ point: CGPoint) {
        do {
            let result = try session.sceneGeometry(at: .init(point))
            guard let id = result.hitLayerId, id != session.selectedSceneLayerID, let clip = session.sceneClip(id: id) else { return }
            session.clipTrackState.clearClipSelection()
            session.selectSceneClip(clip, seekToStart: false)
        } catch { session.show(error) }
    }

    private func resetGesture() {
        gestureStart = nil
        gesturePoint = nil
        target = nil
    }

    private func world(_ point: CGPoint, in rect: CGRect) -> CGPoint {
        CGPoint(x: (point.x - rect.minX) / rect.width * projectSize.width,
                y: (point.y - rect.minY) / rect.height * projectSize.height)
    }

    private func view(_ point: CGPoint, in rect: CGRect) -> CGPoint {
        CGPoint(x: rect.minX + point.x / projectSize.width * rect.width,
                y: rect.minY + point.y / projectSize.height * rect.height)
    }

    private func dragTarget(at point: CGPoint, in rect: CGRect) -> DragTarget? {
        guard let geometry else { return nil }
        if let mask = geometry.mask {
            let handles = maskHandles(mask).compactMap { handle -> (DragTarget, CGFloat)? in
                guard let projected = project(handle.point, with: mask.matrix) else { return nil }
                let location = view(projected, in: rect)
                return (handle, hypot(point.x - location.x, point.y - location.y))
            }
            if let closest = handles.filter({ $0.1 < 15 }).min(by: { $0.1 < $1.1 }) { return closest.0 }
        }
        let outline = geometry.outline.map { view($0.point, in: rect) }
        guard outline.count > 2, let matrix = geometry.parentMatrix else { return nil }
        if let corner = outline.last, session.selectedSceneClip?.kind == "SHAPE",
           hypot(point.x - corner.x, point.y - corner.y) <= 13,
           let pivot = bounds(of: outline).map({ CGPoint(x: $0.midX, y: $0.midY) }) {
            return DragTarget(property: "SCALE", point: world(pivot, in: rect), matrix: matrix)
        }
        let path = polygon(outline, closed: true)
        guard path.contains(point) || bounds(of: outline)?.insetBy(dx: -5, dy: -5).contains(point) == true else { return nil }
        return DragTarget(property: "POSITION", point: .zero, matrix: matrix)
    }

    private func applyDrag(_ drag: DragTarget, from: CGPoint, to: CGPoint) {
        guard let origin = unproject(from, with: drag.matrix), let destination = unproject(to, with: drag.matrix) else { return }
        let delta = CGPoint(x: destination.x - origin.x, y: destination.y - origin.y)
        if drag.property.hasPrefix("MASK_") {
            session.sceneEdit(SceneCommand(kind: "sceneDragMaskPoint", nodeId: drag.nodeID, property: drag.property,
                                           time: MediaTimestamp(seconds: session.projectTime), point: .init(delta)))
            return
        }
        do {
            let details = try session.sceneDetails()
            guard let property = details?.properties.first(where: { $0.property == drag.property && $0.nodeId == drag.nodeID }),
                  !property.ordered else { return }
            var values = property.values
            if drag.property == "SCALE", let pivot = unproject(drag.point, with: drag.matrix) {
                let initial = hypot(origin.x - pivot.x, origin.y - pivot.y)
                guard initial > 0 else { return }
                let ratio = max(0.05, hypot(destination.x - pivot.x, destination.y - pivot.y) / initial)
                values = values.map { $0 * ratio }
            } else {
                values = [values[0] + delta.x, values[1] + delta.y]
            }
            if property.keys.isEmpty {
                session.updateSceneProperty(property, values: values)
            } else {
                session.updateSceneProperty(property, values: values, time: MediaTimestamp(seconds: session.projectTime))
            }
        } catch { session.show(error) }
    }

    private func draw(_ context: GraphicsContext, in rect: CGRect) {
        let highlight = WorkbenchTheme.accent
        if let geometry, session.sceneTool == .select {
            let offset = target?.property == "POSITION" ? dragOffset : .zero
            let outline = geometry.outline.map { outlinePoint in
                let point = view(outlinePoint.point, in: rect)
                return CGPoint(x: point.x + offset.x, y: point.y + offset.y)
            }
            context.stroke(polygon(outline, closed: true), with: .color(highlight), style: StrokeStyle(lineWidth: 1, dash: [4, 4]))
            if let last = outline.last, session.selectedSceneClip?.kind == "SHAPE" {
                dot(last, radius: 4, color: highlight, context: context)
            }
            if let mask = geometry.mask { drawMask(mask, context: context, in: rect) }
        }
        if session.sceneTool == .rectangleMask, let start = gestureStart, let end = gesturePoint {
            let rect = CGRect(x: min(start.x, end.x), y: min(start.y, end.y), width: abs(start.x - end.x), height: abs(start.y - end.y))
            context.stroke(Path(rect), with: .color(.orange), lineWidth: 2)
        }
        if isContourTool {
            let points = contour.map { view($0, in: rect) }
            context.stroke(polygon(points, closed: false), with: .color(.orange), lineWidth: 2)
            for point in points { dot(point, radius: 4, color: .orange, context: context) }
        }
    }

    private func drawMask(_ mask: SceneMask, context: GraphicsContext, in rect: CGRect) {
        func position(_ point: CGPoint) -> CGPoint? { project(point, with: mask.matrix).map { view($0, in: rect) } }
        if let first = mask.topLeft?.point, let last = mask.bottomRight?.point {
            let points = [first, CGPoint(x: last.x, y: first.y), last, CGPoint(x: first.x, y: last.y)].compactMap(position)
            context.stroke(polygon(points, closed: true), with: .color(.orange), lineWidth: 1.5)
        }
        for contour in mask.contours {
            guard let first = contour.nodes.first, let start = position(first.position.point) else { continue }
            var path = Path()
            path.move(to: start)
            for index in contour.nodes.indices {
                let node = contour.nodes[index]
                let next = contour.nodes[(index + 1) % contour.nodes.count]
                guard let control1 = position(adding(node.position.point, node.outHandle.point)),
                      let control2 = position(adding(next.position.point, next.inHandle.point)),
                      let end = position(next.position.point), let nodePoint = position(node.position.point) else { continue }
                path.addCurve(to: end, control1: control1, control2: control2)
                context.stroke(polygon([nodePoint, control1], closed: false), with: .color(.orange.opacity(0.65)), lineWidth: 1)
                context.stroke(polygon([end, control2], closed: false), with: .color(.orange.opacity(0.65)), lineWidth: 1)
            }
            path.closeSubpath()
            context.stroke(path, with: .color(.orange), lineWidth: 1.5)
        }
        for handle in maskHandles(mask) {
            if let point = position(handle.point) {
                let active = target?.nodeID == handle.nodeID && target?.property == handle.property
                let adjusted = active ? adding(point, dragOffset) : point
                dot(adjusted, radius: handle.property.hasSuffix("HANDLE") ? 3 : 4, color: .orange, context: context)
            }
        }
    }

    private func maskHandles(_ mask: SceneMask) -> [DragTarget] {
        if let first = mask.topLeft, let last = mask.bottomRight {
            return [DragTarget(property: "MASK_RECTANGLE_TOP_LEFT", point: first.point, matrix: mask.matrix),
                    DragTarget(property: "MASK_RECTANGLE_BOTTOM_RIGHT", point: last.point, matrix: mask.matrix)]
        }
        return mask.contours.flatMap(\.nodes).flatMap { node in
            // Offset unset controls so each handle can be grabbed independently.
            let inward = node.inHandle.point == .zero ? CGPoint(x: -13, y: -13) : node.inHandle.point
            let outward = node.outHandle.point == .zero ? CGPoint(x: 13, y: 13) : node.outHandle.point
            return [DragTarget(property: "MASK_NODE_POSITION", nodeID: node.id, point: node.position.point, matrix: mask.matrix),
                    DragTarget(property: "MASK_NODE_IN_HANDLE", nodeID: node.id, point: adding(node.position.point, inward), matrix: mask.matrix),
                    DragTarget(property: "MASK_NODE_OUT_HANDLE", nodeID: node.id, point: adding(node.position.point, outward), matrix: mask.matrix)]
        }
    }

    private var dragOffset: CGPoint {
        guard let start = gestureStart, let point = gesturePoint else { return .zero }
        return CGPoint(x: point.x - start.x, y: point.y - start.y)
    }

    private func bounds(of points: [CGPoint]) -> CGRect? {
        guard let first = points.first else { return nil }
        return points.dropFirst().reduce(CGRect(origin: first, size: .zero)) { bounds, point in
            bounds.union(CGRect(origin: point, size: .zero))
        }
    }

    private func polygon(_ points: [CGPoint], closed: Bool) -> Path {
        Path { path in
            guard let first = points.first else { return }
            path.move(to: first)
            for point in points.dropFirst() { path.addLine(to: point) }
            if closed && points.count > 2 { path.closeSubpath() }
        }
    }

    private func dot(_ point: CGPoint, radius: CGFloat, color: Color, context: GraphicsContext) {
        context.fill(Path(ellipseIn: CGRect(x: point.x - radius, y: point.y - radius, width: radius * 2, height: radius * 2)), with: .color(color))
    }

    private func adding(_ lhs: CGPoint, _ rhs: CGPoint) -> CGPoint { CGPoint(x: lhs.x + rhs.x, y: lhs.y + rhs.y) }

    private func project(_ point: CGPoint, with matrix: [Double]) -> CGPoint? {
        guard matrix.count == 9 else { return nil }
        let w = matrix[6] * point.x + matrix[7] * point.y + matrix[8]
        guard w.isFinite, abs(w) > 1e-12 else { return nil }
        let x = (matrix[0] * point.x + matrix[1] * point.y + matrix[2]) / w
        let y = (matrix[3] * point.x + matrix[4] * point.y + matrix[5]) / w
        return x.isFinite && y.isFinite ? CGPoint(x: x, y: y) : nil
    }

    private func unproject(_ point: CGPoint, with matrix: [Double]) -> CGPoint? {
        guard matrix.count == 9 else { return nil }
        let a = matrix[0] - point.x * matrix[6]
        let b = matrix[1] - point.x * matrix[7]
        let c = point.x * matrix[8] - matrix[2]
        let d = matrix[3] - point.y * matrix[6]
        let e = matrix[4] - point.y * matrix[7]
        let f = point.y * matrix[8] - matrix[5]
        let determinant = a * e - b * d
        guard determinant.isFinite, abs(determinant) > 1e-12 else { return nil }
        return CGPoint(x: (c * e - b * f) / determinant, y: (a * f - c * d) / determinant)
    }
}

private struct DragTarget {
    let property: String
    var nodeID: String?
    let point: CGPoint
    let matrix: [Double]
}
