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
    @State private var snapGuides: [Path] = []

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
                .accessibilityElement(children: .ignore)
                .accessibilityLabel("编辑画布")
                .accessibilityIdentifier("scene.canvas.edit-surface")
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
        .onChange(of: session.selectedSceneLayerID) { _, _ in
            resetGesture()
            contour = []
            if session.sceneTool != .select { session.sceneTool = .inactive }
        }
        .onChange(of: session.previewRevision) { _, _ in resetGesture() }
        .onChange(of: session.projectTime) { _, time in
            guard session.sceneTool != .inactive && session.sceneTool != .select, let clip = session.selectedSceneClip,
                  time < clip.start.seconds || time >= clip.end.seconds else { return }
            session.sceneTool = .inactive
        }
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

    private var isEditTool: Bool { session.sceneTool == .select || session.sceneTool == .editMask }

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
        do {
            geometry = try session.sceneGeometry()
        } catch {
            geometry = nil
            session.show(error)
        }
    }

    private func changed(_ gesture: DragGesture.Value, in rect: CGRect) {
        guard projectSize.width > 0 && projectSize.height > 0 && rect.contains(gesture.startLocation) else { return }
        if gestureStart == nil {
            if isEditTool {
                target = dragTarget(at: gesture.startLocation, in: rect)
                if let nodeID = target?.nodeID { session.selectMaskNode(nodeID, in: geometry?.mask) }
            }
            let origin = gesture.startLocation
            gestureStart = session.sceneTool == .rectangleMask
                ? origin.offset(by: snapFrame(in: rect)?.snap(point: origin).offset ?? .zero) : origin
        }
        let snap = snapping(gesture, in: rect)
        gesturePoint = gesture.location.offset(by: snap.offset)
        snapGuides = snap.guides
    }

    private func snapFrame(in rect: CGRect) -> MaskCanvasSnapFrame? {
        guard MobileSettings.shared.maskSnapEnabled, let points = geometry?.snapFrame else { return nil }
        return MaskCanvasSnapFrame(points.map { view($0.point, in: rect) })
    }

    private func snapping(_ gesture: DragGesture.Value, in rect: CGRect) -> MaskSnapResult {
        guard let frame = snapFrame(in: rect) else { return MaskSnapResult() }
        if session.sceneTool == .rectangleMask || isContourTool {
            return frame.snap(point: gesture.location)
        }
        guard let target, let mask = geometry?.mask else { return MaskSnapResult() }
        let delta = CGPoint(x: gesture.translation.width, y: gesture.translation.height)
        if target.property == "MASK_POSITION" {
            return frame.snap(path: displayPath(mask, in: rect), translatedBy: delta)
        }
        if target.corner != nil || target.property == "MASK_NODE_POSITION",
           let worldPoint = project(target.point, with: mask.matrix) {
            return frame.snap(point: view(worldPoint, in: rect).offset(by: delta))
        }
        return MaskSnapResult()
    }

    private func ended(_ gesture: DragGesture.Value, in rect: CGRect) {
        guard gestureStart != nil else { return }
        changed(gesture, in: rect)
        defer { resetGesture() }
        guard let origin = gestureStart, let location = gesturePoint else { return }
        let movement = gesture.location.distance(from: gesture.startLocation)
        let from = world(origin, in: rect)
        let to = world(location, in: rect)
        if session.sceneTool == .rectangleMask, movement > 3, abs(from.x - to.x) > 0.001, abs(from.y - to.y) > 0.001 {
            if session.sceneEdit(SceneCommand(kind: "sceneCreateMask", time: MediaTimestamp(seconds: session.projectTime),
                                              shape: "RECTANGLE", points: [.init(from), .init(to)])) {
                session.sceneTool = .editMask
            }
        } else if isContourTool, movement < 8 {
            contour.append(to)
        } else if isEditTool {
            if movement > 3, let target {
                applyDrag(target, from: from, to: world(location.offset(by: target.displayOffset), in: rect))
            } else if movement <= 3, target?.nodeID == nil, session.sceneTool == .select {
                hitTest(from)
            }
        }
    }

    private func commitContour() {
        let command = SceneCommand(kind: "sceneCreateMask", time: MediaTimestamp(seconds: session.projectTime), shape: "VECTOR",
                                   append: session.sceneTool != .vectorMask, hole: session.sceneTool == .addHole,
                                   points: contour.map(ScenePointValue.init))
        if session.sceneEdit(command) {
            session.sceneTool = .editMask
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
        snapGuides = []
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
            let handles = maskHandles(mask, in: rect).compactMap { handle -> (DragTarget, CGFloat)? in
                guard let projected = project(handle.point, with: mask.matrix) else { return nil }
                let location = view(projected, in: rect).offset(by: handle.displayOffset)
                return (handle, point.distance(from: location))
            }
            if let closest = handles.filter({ $0.1 < 15 }).min(by: { $0.1 < $1.1 }) { return closest.0 }
            if session.sceneTool == .editMask && displayPath(mask, in: rect).contains(point) {
                return DragTarget(property: "MASK_POSITION", point: .zero, matrix: [1, 0, 0, 0, 1, 0, 0, 0, 1])
            }
        }
        if session.sceneTool == .editMask { return nil }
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
                                           time: MediaTimestamp(seconds: session.projectTime), point: .init(delta), corner: drag.corner))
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
        if let geometry, isEditTool {
            let offset = target?.property == "POSITION" ? dragOffset : .zero
            let outline = geometry.outline.map { outlinePoint in
                let point = view(outlinePoint.point, in: rect)
                return CGPoint(x: point.x + offset.x, y: point.y + offset.y)
            }
            context.stroke(polygon(outline, closed: true), with: .color(highlight), style: StrokeStyle(lineWidth: 1, dash: [4, 4]))
            if let last = outline.last, session.selectedSceneClip?.kind == "SHAPE" {
                dot(last, radius: 4, color: highlight, context: context)
            }
            if let mask = geometry.mask { drawMask(previewMask(mask, in: rect), context: context, in: rect) }
        }
        for guide in snapGuides {
            context.stroke(guide, with: .color(.cyan), style: StrokeStyle(lineWidth: 1, dash: [3, 2]))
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

    private func displayPath(_ mask: SceneMask, in rect: CGRect) -> Path {
        let fit = CGAffineTransform(a: rect.width / projectSize.width, b: 0, c: 0,
                                    d: rect.height / projectSize.height, tx: rect.minX, ty: rect.minY)
        return mask.path.applying(mask.canvasTransform.concatenating(fit))
    }

    private func previewMask(_ mask: SceneMask, in rect: CGRect) -> SceneMask {
        guard let target, target.property.hasPrefix("MASK_"), let from = gestureStart, let to = gesturePoint,
              let origin = unproject(world(from, in: rect), with: target.matrix),
              let destination = unproject(world(to.offset(by: target.displayOffset), in: rect), with: target.matrix),
              to.distance(from: from) > 3 else { return mask }
        let delta = CGPoint(x: destination.x - origin.x, y: destination.y - origin.y)
        var result = mask
        if let corner = target.corner {
            result.moveCorner(corner, by: delta)
        } else if target.property == "MASK_POSITION" {
            result.matrix[2] += delta.x
            result.matrix[5] += delta.y
        } else if let ci = mask.contours.firstIndex(where: { row in row.nodes.contains { $0.id == target.nodeID } }),
                  let ni = mask.contours[ci].nodes.firstIndex(where: { $0.id == target.nodeID }) {
            var node = mask.contours[ci].nodes[ni]
            switch target.property {
            case "MASK_NODE_IN_HANDLE": node.inHandle = .init(node.inHandle.point.offset(by: delta))
            case "MASK_NODE_OUT_HANDLE": node.outHandle = .init(node.outHandle.point.offset(by: delta))
            default: node.position = .init(node.position.point.offset(by: delta))
            }
            result.contours[ci].nodes[ni] = node
        }
        return result
    }

    private func drawMask(_ mask: SceneMask, context: GraphicsContext, in rect: CGRect) {
        func position(_ point: CGPoint) -> CGPoint { view(point.applying(mask.canvasTransform), in: rect) }
        context.stroke(displayPath(mask, in: rect), with: .color(.orange), lineWidth: 1.5)
        for handle in maskHandles(mask, in: rect) {
            let point = position(handle.point).offset(by: handle.displayOffset)
            let selected = handle.nodeID != nil && handle.nodeID == session.maskNodeID
            if let parent = handle.nodePosition {
                context.stroke(polygon([position(parent), point], closed: false), with: .color(.orange.opacity(0.7)), lineWidth: 1)
            }
            dot(point, radius: handle.nodePosition != nil ? 4 : (selected ? 6 : 4),
                color: selected ? .cyan : .orange, context: context)
        }
    }

    private func maskHandles(_ mask: SceneMask, in rect: CGRect) -> [DragTarget] {
        if let first = mask.topLeft?.point, let last = mask.bottomRight?.point {
            let corners = [first, CGPoint(x: last.x, y: first.y), last, CGPoint(x: first.x, y: last.y)]
            return corners.enumerated().map { index, point in
                DragTarget(property: "MASK_RECTANGLE", point: point, matrix: mask.matrix, corner: index)
            }
        }
        return mask.contours.flatMap(\.nodes).flatMap { node -> [DragTarget] in
            var handles = [DragTarget(property: "MASK_NODE_POSITION", nodeID: node.id, point: node.position.point, matrix: mask.matrix)]
            if node.id == session.maskNodeID {
                let center = view(node.position.point.applying(mask.canvasTransform), in: rect)
                let vectors = [("MASK_NODE_IN_HANDLE", node.inHandle.point), ("MASK_NODE_OUT_HANDLE", node.outHandle.point)]
                var occupied = vectors.compactMap { _, vector -> CGPoint? in
                    guard vector != .zero else { return nil }
                    return view(node.position.point.offset(by: vector).applying(mask.canvasTransform), in: rect)
                }
                for (name, vector) in vectors {
                    var offset = CGPoint.zero
                    if vector == .zero {
                        offset = MaskHandlePlacement.offset(at: center, in: rect, incoming: name == "MASK_NODE_IN_HANDLE", avoiding: occupied)
                        occupied.append(center.offset(by: offset))
                    }
                    handles.append(DragTarget(property: name, nodeID: node.id, point: node.position.point.offset(by: vector),
                                              matrix: mask.matrix, displayOffset: offset, nodePosition: node.position.point))
                }
            }
            return handles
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
    var corner: Int?
    var displayOffset = CGPoint.zero
    var nodePosition: CGPoint?
}
