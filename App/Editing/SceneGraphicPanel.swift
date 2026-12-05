import SwiftUI

struct SceneGraphicPanel: View {
    let session: WorkbenchSession
    @State private var details: SceneDetails?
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
                if let cue = session.cue, details?.layerId == cue.layerId {
                    SceneMaskPanel(session: session, mask: details?.mask)
                        .id(cue.layerId)
                }
            }
            .frame(maxWidth: .infinity, alignment: .topLeading)
            .padding(10)
        }
        .task(id: "\(session.previewRevision):\(session.selectedSceneLayerID ?? ""):\(session.media.isPlaying ? -1 : session.projectTime)") { refresh() }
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
            session.selectMaskNode(session.maskNodeID, in: details?.mask)
        } catch {
            details = nil
            session.show(error)
        }
    }
}
