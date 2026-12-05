import SwiftUI

extension MobileSettings {
    var maskSnapEnabled: Bool {
        get { value("MaskSnapEnabled")?.boolean ?? true }
        set { set("MaskSnapEnabled", .bool(newValue)) }
    }
}

struct SceneMaskPanel: View {
    let session: WorkbenchSession
    let mask: SceneMask?

    private var time: MediaTimestamp { MediaTimestamp(seconds: session.projectTime) }
    private var contour: SceneMaskContour? { mask?.contours.first { $0.id == session.maskContourID } }
    private var node: SceneMaskNode? { contour?.nodes.first { $0.id == session.maskNodeID } }
    private var canEditTopology: Bool { mask?.kind == "VECTOR" && mask?.topologyLocked == false }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("字幕蒙版").font(.headline)
            toolbar
            if let mask {
                Divider()
                placement(mask)
                if let first = mask.topLeft, let last = mask.bottomRight {
                    geometryField("蒙版左上角", "MASK_RECTANGLE_TOP_LEFT", first)
                    geometryField("蒙版右下角", "MASK_RECTANGLE_BOTTOM_RIGHT", last)
                } else {
                    contourEditor(mask)
                }
                if mask.topologyLocked {
                    Label("节点动画或特效已锁定轮廓结构", systemImage: "lock")
                        .font(.caption).foregroundStyle(.secondary)
                    Button("清除节点关键帧", role: .destructive) {
                        session.sceneEdit(SceneCommand(kind: "sceneClearMaskKeys"))
                    }
                }
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("scene.mask.panel")
    }

    private var toolbar: some View {
        MaskToolLayout {
            HStack(spacing: 2) {
                if mask == nil {
                    tool("拖出矩形", "rectangle.dashed", "rectangle", active: session.sceneTool == .rectangleMask) {
                        session.toggleMaskTool(.rectangleMask)
                    }
                    tool("绘制闭合轮廓", "point.topleft.down.to.point.bottomright.curvepath", "vector",
                         active: session.sceneTool == .vectorMask) { session.toggleMaskTool(.vectorMask) }
                } else {
                    tool("编辑蒙版", "pencil.and.outline", "edit", active: session.sceneTool == .editMask) { session.toggleMaskTool(.editMask) }
                }
            }
            HStack(spacing: 2) {
                tool("追加轮廓", "plus.rectangle.on.rectangle", "add-contour", active: session.sceneTool == .addContour) {
                    session.toggleMaskTool(.addContour)
                }
                tool("挖空轮廓", "rectangle.dashed.badge.record", "add-hole", active: session.sceneTool == .addHole) {
                    session.toggleMaskTool(.addHole)
                }
                tool("删除轮廓", "rectangle.stack.badge.minus", "remove-contour") {
                    session.sceneEdit(SceneCommand(kind: "sceneRemoveContour", contourId: contour?.id, time: time))
                }.disabled(contour == nil)
            }.disabled(!canEditTopology)
            HStack(spacing: 2) {
                tool("吸附到字幕边缘和中心", "arrow.right.to.line", "snap", active: MobileSettings.shared.maskSnapEnabled) {
                    MobileSettings.shared.maskSnapEnabled.toggle()
                }
                tool("反向蒙版", "circle.lefthalf.filled", "invert", active: mask?.inverted == true) {
                    session.sceneEdit(SceneCommand(kind: "sceneInvertMask"))
                }.disabled(mask == nil)
                tool("清除蒙版", "xmark", "clear") {
                    if session.sceneEdit(SceneCommand(kind: "sceneRemoveMask")) { session.sceneTool = .inactive }
                }.disabled(mask == nil)
            }
            HStack(spacing: 2) {
                tool("在后方分割曲线", "plus.circle", "split") {
                    session.sceneEdit(SceneCommand(kind: "sceneSplitSegment", nodeId: node?.id, contourId: contour?.id, time: time))
                }.disabled((mask?.contours.reduce(0) { $0 + $1.nodes.count } ?? 0) >= 10000)
                tool("删除节点", "minus.circle", "remove-node") {
                    session.sceneEdit(SceneCommand(kind: "sceneRemoveNode", nodeId: node?.id, time: time))
                }
            }.disabled(!canEditTopology || node == nil)
        }
    }

    private func tool(_ title: LocalizedStringKey, _ symbol: String, _ id: String,
                      active: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .frame(width: 44, height: 44)
                .background(active ? Color.accentColor.opacity(0.18) : Color.secondary.opacity(0.08),
                            in: RoundedRectangle(cornerRadius: 6))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(Text(title))
        .accessibilityAddTraits(active ? .isSelected : [])
        .help(Text(title))
        .accessibilityIdentifier("scene.mask." + id)
    }

    @ViewBuilder
    private func placement(_ mask: SceneMask) -> some View {
        Text("锚点预设").font(.subheadline)
        ViewThatFits(in: .horizontal) {
            HStack { anchorPresets(mask); MaskPositionDiagram(mask: mask, session: session) }
            VStack(alignment: .leading) { anchorPresets(mask); MaskPositionDiagram(mask: mask, session: session) }
        }
        placementField("锚点", "anchor", mask.anchor)
        placementField("轴心", "pivot", mask.pivot)
        placementField("偏移", "offset", mask.offset)
        Divider()
    }

    private func anchorPresets(_ mask: SceneMask) -> some View {
        Grid(horizontalSpacing: 2, verticalSpacing: 2) {
            ForEach(0..<3, id: \.self) { y in
                GridRow {
                    ForEach(0..<3, id: \.self) { x in
                        let anchor = ScenePointValue(x: Double(x) / 2, y: Double(y) / 2)
                        let selected = mask.anchor == anchor
                        Button {
                            session.sceneEdit(SceneCommand(kind: "sceneMaskPlacement", property: "anchorPreset", time: time, point: anchor))
                        } label: {
                            Image(systemName: selected ? "circle.fill" : "circle")
                                .font(.caption2)
                                .frame(width: 34, height: 34)
                                .background(Color.secondary.opacity(0.08), in: RoundedRectangle(cornerRadius: 3))
                        }
                        .buttonStyle(.plain)
                        .foregroundStyle(selected ? Color.accentColor : .secondary)
                        .accessibilityLabel("锚点")
                        .accessibilityValue(Text(verbatim: anchor.displayCoordinates))
                        .accessibilityAddTraits(selected ? .isSelected : [])
                    }
                }
            }
        }.accessibilityIdentifier("scene.mask.anchor-presets")
    }

    private func placementField(_ label: LocalizedStringKey, _ property: String, _ value: ScenePointValue) -> some View {
        MaskCoordinateEditor(title: label, value: value, identifier: property) { point in
            session.sceneEdit(SceneCommand(kind: "sceneMaskPlacement", property: property, time: time, point: point))
        }
    }

    @ViewBuilder
    private func contourEditor(_ mask: SceneMask) -> some View {
        Picker("轮廓", selection: Binding(get: { contour?.id }, set: { id in
            session.selectMaskNode(mask.contours.first { $0.id == id }?.nodes.first?.id, in: mask)
        })) {
            ForEach(Array(mask.contours.enumerated()), id: \.element.id) { index, item in
                Text("轮廓 \(index + 1)").tag(Optional(item.id))
            }
        }.accessibilityIdentifier("scene.mask.contours")
        if let contour {
            Text("节点").font(.subheadline)
            ScrollViewReader { reader in
                ScrollView {
                    LazyVStack(spacing: 2) {
                        ForEach(Array(contour.nodes.enumerated()), id: \.element.id) { index, point in
                            let selected = point.id == session.maskNodeID
                            Button {
                                session.selectMaskNode(point.id, in: mask)
                            } label: {
                                HStack {
                                    Text("节点 \(index + 1)")
                                    Spacer()
                                    Text(verbatim: point.position.displayCoordinates)
                                }.padding(6).contentShape(Rectangle())
                                    .background(selected ? Color.accentColor.opacity(0.18) : .clear,
                                                in: RoundedRectangle(cornerRadius: 4))
                            }
                            .buttonStyle(.plain).id(point.id)
                            .accessibilityAddTraits(selected ? .isSelected : [])
                            .accessibilityIdentifier("scene.mask.node.\(index)")
                        }
                    }
                }
                .frame(height: min(168, CGFloat(contour.nodes.count) * 34))
                .onChange(of: session.maskNodeID) { _, id in if let id { reader.scrollTo(id) } }
            }
            .font(.caption.monospacedDigit())
        }
        if let node {
            VStack(spacing: 8) {
                geometryField("蒙版节点位置", "MASK_NODE_POSITION", node.position, nodeID: node.id)
                geometryField("蒙版入向控制柄", "MASK_NODE_IN_HANDLE", node.inHandle, nodeID: node.id)
                geometryField("蒙版出向控制柄", "MASK_NODE_OUT_HANDLE", node.outHandle, nodeID: node.id)
            }.id(node.id)
        }
    }

    private func geometryField(_ title: LocalizedStringKey, _ property: String,
                               _ value: ScenePointValue, nodeID: String? = nil) -> some View {
        MaskCoordinateEditor(title: title, value: value, identifier: property) { point in
            session.sceneEdit(SceneCommand(kind: "sceneDragMaskPoint", nodeId: nodeID, property: property,
                                           time: time, point: point, absolute: true))
        }
    }
}

private extension ScenePointValue {
    var displayCoordinates: String {
        [x, y].map { $0.formatted(.number.precision(.fractionLength(0...2))) }.joined(separator: ", ")
    }
}

private struct MaskToolLayout: Layout {
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        arrangement(width: proposal.width ?? .infinity, subviews: subviews).size
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let positions = arrangement(width: bounds.width, subviews: subviews).positions
        for (subview, point) in zip(subviews, positions) {
            subview.place(at: CGPoint(x: bounds.minX + point.x, y: bounds.minY + point.y), anchor: .topLeading, proposal: .unspecified)
        }
    }

    private func arrangement(width: CGFloat, subviews: Subviews) -> (size: CGSize, positions: [CGPoint]) {
        var size = CGSize.zero
        var positions: [CGPoint] = []
        var x: CGFloat = 0
        var y: CGFloat = 0
        for view in subviews {
            let item = view.sizeThatFits(.unspecified)
            if x > 0 && x + item.width > width { x = 0; y = size.height + 4 }
            positions.append(CGPoint(x: x, y: y))
            size.width = max(size.width, x + item.width)
            size.height = max(size.height, y + item.height)
            x += item.width + 8
        }
        return (size, positions)
    }
}

private struct MaskCoordinateEditor: View {
    let title: LocalizedStringKey
    let value: ScenePointValue
    let identifier: String
    let save: (ScenePointValue) -> Bool
    @State private var x = ""
    @State private var y = ""
    @FocusState private var focus: String?

    private var format: FloatingPointFormatStyle<Double> {
        .number.grouping(.never).precision(.fractionLength(0...8))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(title).font(.caption).foregroundStyle(.secondary)
            HStack(spacing: 4) {
                field("X", $x)
                field("Y", $y)
                if x != value.x.formatted(format) || y != value.y.formatted(format) {
                    Button("应用", systemImage: "checkmark") { commit() }
                        .labelStyle(.iconOnly).disabled(parsed == nil)
                }
            }
        }
        .onChange(of: value, initial: true) { _, _ in reset() }
    }

    private func field(_ axis: String, _ binding: Binding<String>) -> some View {
        HStack(spacing: 3) {
            Text(verbatim: axis).font(.caption2)
            TextField(axis, text: binding).textFieldStyle(.roundedBorder)
                .keyboardType(.numbersAndPunctuation).font(.caption.monospacedDigit())
                .focused($focus, equals: axis).onSubmit(commit)
                .accessibilityLabel(Text("\(Text(title)) \(axis)"))
                .accessibilityIdentifier("scene.mask.\(identifier).\(axis)")
        }
    }

    private var parsed: ScenePointValue? {
        func number(_ text: String, original: Double) -> Double? {
            if text == original.formatted(format) { return original }
            return try? Double(text, format: format, lenient: false)
        }
        guard let x = number(x, original: value.x), let y = number(y, original: value.y),
              x.isFinite, y.isFinite else { return nil }
        return ScenePointValue(x: x, y: y)
    }

    private func commit() {
        guard let parsed, save(parsed) else { return }
        x = parsed.x.formatted(format)
        y = parsed.y.formatted(format)
        focus = nil
    }

    private func reset() {
        x = value.x.formatted(format)
        y = value.y.formatted(format)
    }
}

private struct MaskPositionDiagram: View {
    let mask: SceneMask
    let session: WorkbenchSession

    var body: some View {
        Canvas { context, size in
            guard let snapshot = session.snapshot, snapshot.width > 0, snapshot.height > 0 else { return }
            let canvas = CGSize(width: snapshot.width, height: snapshot.height)
            let scale = min((size.width - 8) / canvas.width, (size.height - 8) / canvas.height)
            let frame = CGRect(x: (size.width - canvas.width * scale) / 2, y: (size.height - canvas.height * scale) / 2,
                               width: canvas.width * scale, height: canvas.height * scale)
            func display(_ p: CGPoint) -> CGPoint { CGPoint(x: frame.minX + p.x * scale, y: frame.minY + p.y * scale) }
            context.stroke(Path(frame), with: .color(.secondary), lineWidth: 1)
            let anchor = display(CGPoint(x: mask.anchor.x * canvas.width, y: mask.anchor.y * canvas.height))
            let origin = mask.referenceOrigin.point
            let transform = mask.canvasTransform
            let bounds = CGRect(origin: origin, size: CGSize(width: mask.referenceSize.x, height: mask.referenceSize.y))
            var box = Path(bounds).applying(transform)
            box = box.applying(CGAffineTransform(a: scale, b: 0, c: 0, d: scale, tx: frame.minX, ty: frame.minY))
            context.stroke(box, with: .color(.orange), lineWidth: 1)
            let pivot = display(CGPoint(x: origin.x + mask.referenceSize.x * mask.pivot.x,
                                        y: origin.y + mask.referenceSize.y * mask.pivot.y).applying(transform))
            var line = Path()
            line.move(to: anchor); line.addLine(to: pivot)
            context.stroke(line, with: .color(.secondary), style: StrokeStyle(lineWidth: 1, dash: [2, 2]))
            context.fill(Path(ellipseIn: CGRect(x: anchor.x - 3, y: anchor.y - 3, width: 6, height: 6)), with: .color(.accentColor))
            context.stroke(Path(ellipseIn: CGRect(x: pivot.x - 4, y: pivot.y - 4, width: 8, height: 8)), with: .color(.orange))
        }.frame(width: 152, height: 108).accessibilityHidden(true)
    }
}
