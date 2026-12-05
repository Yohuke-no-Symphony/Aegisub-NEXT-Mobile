import SwiftUI

struct SceneAnimationPanel: View {
    let session: WorkbenchSession
    let openEffect: (String) -> Void
    @State private var details: SceneDetails?
    @State private var propertyID: String?
    @State private var selectedKey: MediaTimestamp?
    @State private var drawingState = "NORMAL"
    @State private var expandedGroup: EffectPropertyGroup? = .transform

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if let clip = session.selectedSceneClip, let details, details.layerId == clip.id {
                if clip.subtitleId != nil {
                    subtitleScope(details)
                }
                if UIDevice.current.userInterfaceIdiom == .phone {
                    phonePropertyEditor(details)
                } else {
                    ForEach(EffectPropertyGroup.allCases, id: \.self) { group in
                        let properties = details.properties.filter { EffectPropertyGroup($0.property) == group }
                        if !properties.isEmpty {
                            propertySection(group, properties: properties, mask: details.mask)
                        }
                    }
                }
                effectStack(details.effectRows)
            }
        }
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .task(id: refreshKey) { refresh() }
        .onChange(of: propertyID) { _, _ in selectedKey = nil }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("scene.animation.panel")
    }

    @ViewBuilder
    private func phonePropertyEditor(_ details: SceneDetails) -> some View {
        if let property = details.properties.first(where: { $0.id == propertyID }) {
            VStack(alignment: .leading, spacing: 4) {
                Menu {
                    Picker("动画属性", selection: $propertyID) {
                        ForEach(EffectPropertyGroup.allCases, id: \.self) { group in
                            let entries = details.properties.filter { EffectPropertyGroup($0.property) == group }
                            if !entries.isEmpty {
                                Section(group.title) {
                                    ForEach(entries) { entry in
                                        Text(propertyName(entry.property, nodeID: entry.nodeId, mask: details.mask))
                                            .tag(Optional(entry.id))
                                    }
                                }
                            }
                        }
                    }
                    .pickerStyle(.inline)
                } label: {
                    HStack(spacing: 8) {
                        Label(propertyName(property.property, nodeID: property.nodeId, mask: details.mask),
                              systemImage: EffectPropertyGroup(property.property).icon)
                        Spacer(minLength: 0)
                        Image(systemName: "chevron.up.chevron.down")
                    }
                    .frame(minHeight: 44)
                    .contentShape(Rectangle())
                }
                .font(.subheadline.weight(.semibold))
                .tint(.primary)
                .accessibilityLabel("动画属性")
                .accessibilityValue(propertyName(property.property, nodeID: property.nodeId, mask: details.mask))
                .accessibilityIdentifier("scene.animation.choose-property")
                Divider()
                ScenePropertyEditor(session: session, target: property, selectedKey: $selectedKey)
                    .id(property.id)
            }
            .padding(.horizontal, 10)
            .padding(.bottom, 6)
            .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 8))
        }
    }

    private func propertySection(_ group: EffectPropertyGroup, properties: [SceneProperty], mask: SceneMask?) -> some View {
        DisclosureGroup(isExpanded: Binding(get: { expandedGroup == group }, set: { expanded in
            expandedGroup = expanded ? group : nil
            if expanded, !properties.contains(where: { $0.id == propertyID }) {
                propertyID = properties.first?.id
            }
        })) {
            VStack(alignment: .leading, spacing: 0) {
                ForEach(properties) { property in
                    Divider()
                    HStack(spacing: 4) {
                        Button {
                            propertyID = property.id
                        } label: {
                            HStack {
                                Text(propertyName(property.property, nodeID: property.nodeId, mask: mask))
                                    .foregroundStyle(.primary)
                                Spacer(minLength: 4)
                                if propertyID == property.id {
                                    Image(systemName: "checkmark")
                                        .foregroundStyle(WorkbenchTheme.accent)
                                } else {
                                    Text(property.values.map { $0.formatted(.number.precision(.fractionLength(0...2))) }.joined(separator: ", "))
                                        .foregroundStyle(.secondary)
                                        .lineLimit(1)
                                    Image(systemName: "chevron.right")
                                }
                            }
                            .frame(minHeight: 36)
                            .contentShape(.rect)
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(propertyID == property.id ? .isSelected : [])
                        if propertyID != property.id && !property.ordered {
                            Button("添加关键帧", systemImage: "plus.diamond") {
                                if session.addSceneKeyframeAtPlayhead(property, values: property.values) != nil {
                                    propertyID = property.id
                                }
                            }
                            .labelStyle(KeyframeActionLabelStyle())
                            .tint(.primary)
                            .accessibilityValue(propertyName(property.property, nodeID: property.nodeId, mask: mask))
                        }
                    }
                    if propertyID == property.id {
                        ScenePropertyEditor(session: session, target: property, selectedKey: $selectedKey)
                            .id(property.id)
                            .padding(.bottom, 8)
                    }
                }
            }
            .font(.subheadline)
            .accessibilityElement(children: .contain)
            .accessibilityIdentifier("scene.animation.property")
        } label: {
            Label(group.title, systemImage: group.icon)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.primary)
                .padding(.vertical, 4)
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 4)
        .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 8))
    }

    private var refreshKey: String {
        let time = session.media.isPlaying ? 0 : session.projectTime
        return "\(session.previewRevision):\(session.selectedSceneLayerID ?? ""):\(session.sceneRangeID ?? ""):\(drawingState):\(time)"
    }

    private func refresh() {
        do {
            let next = try session.sceneDetails(state: drawingState)
            details = next
            if next?.properties.contains(where: { $0.id == propertyID }) != true {
                let first = next?.properties.first { EffectPropertyGroup($0.property) == expandedGroup } ?? next?.properties.first
                propertyID = first?.id
                if expandedGroup != nil {
                    expandedGroup = first.map { EffectPropertyGroup($0.property) }
                }
            }
        } catch {
            details = nil
            session.show(error)
        }
    }

    private func subtitleScope(_ details: SceneDetails) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            LabeledContent("文字范围") {
                HStack(spacing: 6) {
                    Picker("文字范围", selection: Binding(get: { session.sceneRangeID }, set: { session.sceneRangeID = $0 })) {
                        Text("整行").tag(String?.none)
                        ForEach(details.ranges) { range in
                            Text(range.text).lineLimit(1).tag(Optional(range.id))
                        }
                    }
                    .labelsHidden()
                    if let cue = session.cue {
                        Button("使用选中文字", systemImage: "text.selection") { session.createSceneTextRange() }
                            .disabled(session.richSelection(for: cue).length == 0)
                        if let rangeID = session.sceneRangeID {
                            Button("删除范围", systemImage: "trash", role: .destructive) {
                                if session.sceneEdit(SceneCommand(kind: "sceneRemoveRange", subtitleId: cue.id, rangeId: rangeID)) {
                                    session.sceneRangeID = nil
                                }
                            }
                        }
                    }
                }
                .labelStyle(.iconOnly)
            }
            LabeledContent("绘制状态") {
                Picker("绘制状态", selection: $drawingState) {
                    Text("普通").tag("NORMAL")
                    Text("卡拉 OK 高亮").tag("ACTIVE")
                    Text("卡拉 OK 未高亮").tag("INACTIVE")
                }
                .labelsHidden()
            }
        }
        .pickerStyle(.menu)
        .font(.subheadline)
    }

    private func effectStack(_ rows: [SceneEffectRow]) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            if !rows.isEmpty {
                Divider()
                Text("片段特效栈").font(.subheadline.weight(.semibold))
                ForEach(Array(rows.enumerated()), id: \.element.id) { index, row in
                    Button {
                        activate(row)
                    } label: {
                        HStack {
                            Image(systemName: row.instanceId == nil ? "diamond" : "sparkles")
                            Text(row.name ?? propertyName(row.property ?? "", nodeID: row.nodeId, mask: details?.mask))
                            Spacer()
                            Image(systemName: "chevron.right").font(.caption2)
                        }
                        .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .contextMenu {
                        if index > 0 {
                            Button("上移", systemImage: "arrow.up") { reorder(row, before: rows[index - 1]) }
                        }
                        if index + 1 < rows.count {
                            Button("下移", systemImage: "arrow.down") { reorder(row, before: index + 2 < rows.count ? rows[index + 2] : nil) }
                        }
                    }
                    .padding(.vertical, 5)
                }
            }
        }
    }

    private func activate(_ row: SceneEffectRow) {
        if let instanceID = row.instanceId {
            openEffect(instanceID)
            return
        }
        session.sceneRangeID = row.rangeId
        drawingState = row.state ?? "NORMAL"
        if let property = row.property { expandedGroup = EffectPropertyGroup(property) }
        propertyID = row.id
    }

    private func reorder(_ row: SceneEffectRow, before: SceneEffectRow?) {
        session.sceneEdit(SceneCommand(kind: "sceneMoveEffectRow", row: row, before: before))
    }
}

@MainActor
private func propertyName(_ property: String, nodeID: String? = nil, mask: SceneMask? = nil) -> String {
    let label: String
    switch property {
    case "POSITION": label = "位置"
    case "SCALE": label = "缩放"
    case "ROTATION": label = "旋转"
    case "ROTATION_3D": label = "三轴旋转"
    case "ROTATION_X": label = "X 轴旋转"
    case "ROTATION_Y": label = "Y 轴旋转"
    case "OPACITY": label = "不透明度"
    case "FILL": label = "填充色"
    case "STROKE": label = "描边色"
    case "STROKE_WIDTH": label = "描边宽度"
    case "BLUR": label = "模糊"
    case "PATH_PROGRESS": label = "路径进度"
    case "MASK_RECTANGLE_TOP_LEFT": label = "蒙版左上角"
    case "MASK_RECTANGLE_BOTTOM_RIGHT": label = "蒙版右下角"
    case "MASK_POSITION": label = "蒙版位置"
    case "MASK_SCALE": label = "蒙版缩放"
    case "MASK_ROTATION": label = "蒙版旋转"
    case "MASK_NODE_POSITION": label = "蒙版节点位置"
    case "MASK_NODE_IN_HANDLE": label = "蒙版入向控制柄"
    case "MASK_NODE_OUT_HANDLE": label = "蒙版出向控制柄"
    case "LETTER_SPACING": label = "字距"
    case "FONT_SIZE": label = "字号"
    case "FILL_BLUR": label = "填充模糊"
    case "STROKE_BLUR": label = "描边模糊"
    case "SHADOW_OFFSET": label = "阴影偏移"
    case "SHADOW_BLUR": label = "阴影模糊"
    case "SHADOW_COLOR": label = "阴影色"
    case "PERSPECTIVE_DISTANCE": label = "透视距离"
    default: label = property
    }
    let title = String(localized: String.LocalizationValue(label), locale: MobileSettings.shared.locale)
    if let nodeID, let index = mask?.contours.flatMap(\.nodes).firstIndex(where: { $0.id == nodeID }) {
        return "\(title) \(index + 1)"
    }
    return title
}

private enum EffectPropertyGroup: CaseIterable {
    case transform, typography, fill, stroke, shadow, composite, mask, path, other

    init(_ property: String) {
        switch property {
        case "FONT_SIZE", "LETTER_SPACING": self = .typography
        case "OPACITY", "BLUR": self = .composite
        case "PERSPECTIVE_DISTANCE": self = .transform
        default:
            switch property.split(separator: "_").first {
            case "POSITION", "SCALE", "ROTATION": self = .transform
            case "FILL": self = .fill
            case "STROKE": self = .stroke
            case "SHADOW": self = .shadow
            case "MASK": self = .mask
            case "PATH": self = .path
            default: self = .other
            }
        }
    }

    var title: LocalizedStringKey {
        switch self {
        case .transform: "变换"
        case .typography: "排版"
        case .fill: "填充"
        case .stroke: "描边"
        case .shadow: "阴影"
        case .composite: "合成"
        case .mask: "蒙版"
        case .path: "路径"
        case .other: "其他属性"
        }
    }

    var icon: String {
        switch self {
        case .transform: "move.3d"
        case .typography: "textformat.size"
        case .fill: "paintbrush"
        case .stroke: "pencil.tip"
        case .shadow: "square.2.layers.3d"
        case .composite: "square.on.square"
        case .mask: "rectangle.dashed"
        case .path: "point.topleft.down.to.point.bottomright.curvepath"
        case .other: "slider.horizontal.3"
        }
    }
}
