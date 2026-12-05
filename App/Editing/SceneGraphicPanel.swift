import SwiftUI

struct SceneGraphicPanel: View {
    let session: WorkbenchSession
    @State private var details: SceneDetails?
    @State private var contourID: String?
    @State private var nodeID: String?
    @State private var width = 0.0
    @State private var height = 0.0
    @State private var radius = 0.0

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    Menu("添加图形", systemImage: "plus") {
                        Button("矩形") { session.addSceneShape("RECTANGLE", name: "矩形") }
                        Button("圆角矩形") { session.addSceneShape("ROUNDED_RECTANGLE", name: "圆角矩形") }
                        Button("椭圆") { session.addSceneShape("ELLIPSE", name: "椭圆") }
                        Button("直线") { session.addSceneShape("LINE", name: "直线") }
                        Button("箭头") { session.addSceneShape("ARROW", name: "箭头") }
                    }
                    .accessibilityIdentifier("scene.graphics.add")
                    Spacer()
                    Button(session.sceneTool == .inactive ? "编辑画布" : "退出画布编辑", systemImage: "viewfinder") {
                        session.sceneTool = session.sceneTool == .inactive ? .select : .inactive
                    }
                }
                if details?.shape != nil { shapeEditor }
                if session.cue != nil { maskEditor }
            }
            .frame(maxWidth: .infinity, alignment: .topLeading)
            .padding(10)
        }
        .task(id: "\(session.previewRevision):\(session.selectedSceneLayerID ?? "")") { refresh() }
        .accessibilityIdentifier("scene.graphics.panel")
    }

    private var shapeEditor: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(session.selectedSceneClip?.name ?? "图形").font(.headline)
            HStack(spacing: 8) {
                numberField("宽度", $width)
                numberField("高度", $height)
                if details?.shape?.kind == "ROUNDED_RECTANGLE" { numberField("圆角", $radius) }
            }
            HStack {
                Button("保存几何") {
                    session.sceneEdit(SceneCommand(kind: "sceneShapeSize", width: width, height: height, cornerRadius: radius))
                }
                .disabled(width <= 0 || height <= 0)
                Menu("图形操作", systemImage: "ellipsis") {
                    if details?.shape?.kind != "PATH" {
                        Button("转换为路径", systemImage: "point.topleft.down.to.point.bottomright.curvepath") {
                            session.sceneEdit(SceneCommand(kind: "sceneShapePath"))
                        }
                    }
                    Button("删除图形", systemImage: "trash", role: .destructive) {
                        session.sceneEdit(SceneCommand(kind: "sceneRemoveShape"))
                    }
                }
            }
            .font(.caption)
        }
    }

    private var maskEditor: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("字幕蒙版").font(.headline)
            Menu("绘制蒙版", systemImage: "pencil.and.outline") {
                Button("拖出矩形", systemImage: "rectangle.dashed") { session.sceneTool = .rectangleMask }
                Button("绘制闭合轮廓", systemImage: "point.topleft.down.to.point.bottomright.curvepath") { session.sceneTool = .vectorMask }
                if details?.mask?.kind == "VECTOR" {
                    Button("追加轮廓") { session.sceneTool = .addContour }
                        .disabled(details?.mask?.topologyLocked == true)
                    Button("挖空轮廓") { session.sceneTool = .addHole }
                        .disabled(details?.mask?.topologyLocked == true)
                }
            }
            .accessibilityIdentifier("scene.mask.draw")
            if let mask = details?.mask {
                Toggle("反向蒙版", isOn: Binding(get: { mask.inverted }, set: { value in
                    session.sceneEdit(SceneCommand(kind: "sceneInvertMask", inverted: value))
                }))
                if mask.topologyLocked {
                    Label("节点形变已锁定轮廓结构", systemImage: "lock")
                        .font(.caption).foregroundStyle(.secondary)
                    Button("清除节点关键帧", role: .destructive) {
                        session.sceneEdit(SceneCommand(kind: "sceneClearMaskKeys"))
                    }
                }
                if !mask.contours.isEmpty { topologyEditor(mask) }
                Button("清除蒙版", systemImage: "trash", role: .destructive) {
                    session.sceneEdit(SceneCommand(kind: "sceneRemoveMask"))
                }
            }
        }
    }

    private func topologyEditor(_ mask: SceneMask) -> some View {
        HStack {
            Picker("轮廓", selection: $contourID) {
                ForEach(Array(mask.contours.enumerated()), id: \.element.id) { index, contour in
                    Text("轮廓 \(index + 1)").tag(Optional(contour.id))
                }
            }
            .onChange(of: contourID) { _, id in nodeID = mask.contours.first { $0.id == id }?.nodes.first?.id }
            if let contour = mask.contours.first(where: { $0.id == contourID }) {
                Picker("节点", selection: $nodeID) {
                    ForEach(Array(contour.nodes.enumerated()), id: \.element.id) { index, node in
                        Text("节点 \(index + 1)").tag(Optional(node.id))
                    }
                }
                Menu("节点操作", systemImage: "ellipsis") {
                    Button("在后方分割曲线") {
                        session.sceneEdit(SceneCommand(kind: "sceneSplitSegment", nodeId: nodeID, contourId: contourID))
                    }
                    Button("删除节点", role: .destructive) {
                        session.sceneEdit(SceneCommand(kind: "sceneRemoveNode", nodeId: nodeID))
                    }
                    Button("删除轮廓", role: .destructive) {
                        session.sceneEdit(SceneCommand(kind: "sceneRemoveContour", contourId: contourID))
                    }
                }
                .disabled(mask.topologyLocked)
            }
        }
        .font(.caption)
    }

    private func numberField(_ label: String, _ value: Binding<Double>) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label).font(.caption2).foregroundStyle(.secondary)
            TextField(label, value: value, format: .number.precision(.fractionLength(0...3)))
                .keyboardType(.numbersAndPunctuation)
                .textFieldStyle(.roundedBorder)
        }
    }

    private func refresh() {
        do {
            details = try session.sceneDetails()
            width = details?.shape?.width ?? 0
            height = details?.shape?.height ?? 0
            radius = details?.shape?.cornerRadius ?? 0
            let contours = details?.mask?.contours ?? []
            if !contours.contains(where: { $0.id == contourID }) { contourID = contours.first?.id }
            let nodes = contours.first { $0.id == contourID }?.nodes ?? []
            if !nodes.contains(where: { $0.id == nodeID }) { nodeID = nodes.first?.id }
        } catch {
            details = nil
            session.show(error)
        }
    }
}
