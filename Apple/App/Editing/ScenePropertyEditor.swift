import SwiftUI

struct ScenePropertyEditor: View {
    let session: WorkbenchSession
    let target: SceneProperty
    @Binding var selectedKey: MediaTimestamp?
    @State private var values: [Double] = []
    @State private var curves: [SceneCurve] = []
    @State private var moveTime = ""
    @State private var showKeyDetails = false
    @State private var transformDraft: OrderedTransformDraft?
    @State private var columnCapacity = 1
    @State private var narrowActionBar = false
    @ScaledMetric(relativeTo: .body) private var minimumFieldWidth = 66.0
    @FocusState private var focusedField: Field?

    private enum Field: Hashable {
        case value(Int), exponent(Int), time
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            if target.ordered {
                OrderedTransformEditor(session: session, target: target)
            } else {
                HStack(alignment: .bottom, spacing: 6) {
                    valueFields
                        .layoutPriority(1)
                    actionBar
                }
                .frame(maxWidth: .infinity)
                .onGeometryChange(for: Bool.self) { [minimumFieldWidth] geometry in
                    geometry.size.width < minimumFieldWidth + 3 * 44 + 6
                } action: { narrowActionBar = $0 }
                if !target.keys.isEmpty { keyStrip }
                if selectedKey != nil {
                    if UIDevice.current.userInterfaceIdiom == .phone {
                        DisclosureGroup("插值与时间", isExpanded: $showKeyDetails) {
                            keyDetails
                        }
                        .font(.subheadline)
                        .accessibilityIdentifier("scene.animation.key-details")
                    } else {
                        keyDetails
                    }
                }
            }
        }
        .sheet(item: $transformDraft) { draft in
            OrderedTransformEditPanel(session: session, target: target, draft: draft)
        }
        .onChange(of: selectedKey, initial: true) { _, next in
            if next == nil { showKeyDetails = false }
            loadDraft()
        }
        .onChange(of: target.values) { _, _ in if focusedField == nil { loadDraft() } }
        .onChange(of: target.keys.map(\.time)) { _, keys in
            if let selectedKey, !keys.contains(selectedKey) { self.selectedKey = nil }
        }
    }

    private var valueFields: some View {
        let fitting = max(1, min(columnCapacity, values.count))
        let count = values.count == 4 && fitting == 3 ? 2 : fitting
        let rows = (values.count + count - 1) / count
        return Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 5) {
            ForEach(0..<rows, id: \.self) { row in
                GridRow {
                    ForEach(0..<count, id: \.self) { column in
                        let index = row * count + column
                        if values.indices.contains(index) {
                            VStack(alignment: .leading, spacing: 3) {
                                Text(component(index)).font(.caption2).foregroundStyle(.secondary)
                                TextField(component(index), value: $values[index], format: .number.precision(.fractionLength(0...5)))
                                    .keyboardType(.numbersAndPunctuation)
                                    .textFieldStyle(.roundedBorder)
                                    .font(.caption.monospacedDigit())
                                    .focused($focusedField, equals: .value(index))
                                    .accessibilityIdentifier("scene.animation.value.\(index)")
                            }
                            .frame(maxWidth: .infinity, alignment: .leading)
                        }
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .onGeometryChange(for: Int.self) { [minimumFieldWidth] geometry in
            max(1, Int((geometry.size.width + 6) / (minimumFieldWidth + 6)))
        } action: { columnCapacity = $0 }
    }

    private var keyDetails: some View {
        VStack(alignment: .leading, spacing: 6) {
            curveFields
            timeEditor
        }
    }

    private var curveFields: some View {
        VStack(alignment: .leading, spacing: 4) {
            ForEach(curves.indices, id: \.self) { index in
                HStack {
                    Text(component(index)).font(.caption2).foregroundStyle(.secondary)
                    Picker("插值", selection: Binding(get: { curves[index].interpolation }, set: { value in
                        let exponent = curves[index].exponent
                        curves[index] = SceneCurve(interpolation: value, exponent: exponent)
                    })) {
                        ForEach(SceneInterpolation.allCases) { Text($0.title).tag($0) }
                    }
                    .pickerStyle(.menu)
                    if curves[index].interpolation == .power {
                        TextField("指数", value: $curves[index].exponent, format: .number.precision(.fractionLength(0...3)))
                            .keyboardType(.numbersAndPunctuation)
                            .textFieldStyle(.roundedBorder)
                            .focused($focusedField, equals: .exponent(index))
                    }
                }
                .font(.caption)
            }
        }
    }

    private var timeEditor: some View {
        HStack(spacing: 6) {
            TextField("目标时间", text: $moveTime)
                .textFieldStyle(.roundedBorder)
                .keyboardType(.numbersAndPunctuation)
                .focused($focusedField, equals: .time)
            Button("移动", systemImage: "arrow.left.and.right") {
                guard let selectedKey, let time = MediaTimestamp.parse(moveTime) else { return }
                if session.sceneEdit(SceneCommand(kind: "sceneMoveKey", nodeId: target.nodeId, rangeId: target.rangeId,
                                                  state: target.state, property: target.property, time: selectedKey, newTime: time)) {
                    self.selectedKey = nil
                    session.seek(time.seconds)
                }
            }
            .disabled(MediaTimestamp.parse(moveTime) == nil || selectedKey?.display == moveTime)
        }
        .font(.caption.monospacedDigit())
    }

    private var actionBar: some View {
        HStack(spacing: 0) {
            if let selectedKey {
                Button("更新关键帧", systemImage: "checkmark.diamond") {
                    if session.updateSceneProperty(target, values: values, time: selectedKey, curves: curves) { focusedField = nil }
                }
                    .accessibilityIdentifier("scene.animation.update-key")
            } else {
                Button("添加关键帧", systemImage: "plus.diamond") {
                    if let time = session.addSceneKeyframeAtPlayhead(target, values: values) {
                        selectedKey = target.keys.first { $0.time == time }?.time
                        focusedField = nil
                    }
                }
                .accessibilityIdentifier("scene.animation.add-key")
            }
            if selectedKey != nil || target.keys.isEmpty {
                if UIDevice.current.userInterfaceIdiom == .phone || narrowActionBar {
                    Menu {
                        secondaryActions.labelStyle(.titleAndIcon)
                    } label: {
                        Label("更多", systemImage: "ellipsis.circle")
                    }
                    .accessibilityIdentifier("scene.animation.key-options")
                } else {
                    secondaryActions
                }
            }
        }
        .labelStyle(KeyframeActionLabelStyle())
        .buttonStyle(.borderless)
        .tint(.primary)
        .fixedSize()
    }

    @ViewBuilder private var secondaryActions: some View {
        if let selectedKey {
            Button("返回播放头编辑", systemImage: "scope") { self.selectedKey = nil }
            Button("删除关键帧", systemImage: "trash", role: .destructive) {
                if session.sceneEdit(SceneCommand(kind: "sceneRemoveKey", nodeId: target.nodeId, rangeId: target.rangeId,
                                                  state: target.state, property: target.property, time: selectedKey)) {
                    self.selectedKey = nil
                }
            }
            .accessibilityIdentifier("scene.animation.delete-key")
        } else {
            Button("设为基础值", systemImage: "checkmark") {
                if session.updateSceneProperty(target, values: values) { focusedField = nil }
            }
            .disabled(target.property == "PATH_PROGRESS")
            Button("新增有序变换", systemImage: "point.topleft.down.to.point.bottomright.curvepath") {
                transformDraft = OrderedTransformDraft(session: session, target: target)
            }
            .accessibilityIdentifier("scene.transform.add")
        }
    }

    private var keyStrip: some View {
        ScrollView(.horizontal) {
            HStack(spacing: 7) {
                ForEach(target.keys) { key in
                    Button {
                        selectedKey = key.time
                        session.seek(key.time.seconds)
                    } label: {
                        Label(key.time.display, systemImage: selectedKey == key.time ? "diamond.fill" : "diamond")
                            .font(.caption2.monospacedDigit())
                    }
                    .buttonStyle(.bordered)
                    .tint(selectedKey == key.time ? WorkbenchTheme.accent : .secondary)
                }
            }
        }
    }

    private func component(_ index: Int) -> String {
        switch values.count {
        case 4: ["R", "G", "B", "A"][index]
        case 3: ["X", "Y", "Z"][index]
        case 2: ["X", "Y"][index]
        default: "数值"
        }
    }

    private func loadDraft() {
        let key = target.keys.first { $0.time == selectedKey }
        values = key?.values ?? target.values
        curves = key?.curves ?? Array(repeating: SceneCurve(), count: values.count)
        moveTime = key?.time.display ?? ""
    }
}

struct KeyframeActionLabelStyle: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        Label(configuration)
            .labelStyle(.iconOnly)
            .frame(width: 44, height: 44)
            .contentShape(Rectangle())
    }
}
