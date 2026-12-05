import SwiftUI

struct OrderedTransformEditor: View {
    let session: WorkbenchSession
    let target: SceneProperty
    @State private var draft: OrderedTransformDraft?

    private var operations: [SceneTransformOperation] { target.operations ?? [] }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if !operations.isEmpty {
                Text("有序变换").font(.subheadline.weight(.semibold))
                ForEach(Array(operations.enumerated()), id: \.element.id) { index, operation in
                    Button {
                        edit(operation)
                    } label: {
                        HStack {
                            Image(systemName: "point.topleft.down.to.point.bottomright.curvepath")
                            VStack(alignment: .leading, spacing: 2) {
                                Text(modeLabel(operation.mode))
                                Text("\(SceneTransformTime.display(operation.start)) – \(SceneTransformTime.display(operation.end))")
                                    .font(.caption.monospacedDigit())
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            Image(systemName: "chevron.right").font(.caption)
                        }
                        .contentShape(.rect)
                    }
                    .buttonStyle(.bordered)
                    .contextMenu {
                        if index > 0 {
                            Button("上移", systemImage: "arrow.up") { move(operation, to: index - 1) }
                        }
                        if index + 1 < operations.count {
                            Button("下移", systemImage: "arrow.down") { move(operation, to: index + 1) }
                        }
                        Button("删除变换", systemImage: "trash", role: .destructive) { mutate("sceneRemoveTransform", operation.id) }
                    }
                }
            }
            Button("新增有序变换", systemImage: "plus") { edit(nil) }
                .accessibilityIdentifier("scene.transform.add")
        }
        .sheet(item: $draft) { draft in
            OrderedTransformEditPanel(session: session, target: target, draft: draft)
        }
        .accessibilityIdentifier("scene.transform.list")
    }

    private func edit(_ operation: SceneTransformOperation?) {
        draft = OrderedTransformDraft(session: session, target: target, operation: operation)
    }

    private func move(_ operation: SceneTransformOperation, to index: Int) {
        mutate("sceneMoveTransform", operation.id, index: index)
    }

    private func mutate(_ kind: String, _ id: String, index: Int? = nil) {
        guard let layerID = session.selectedSceneLayerID else { return }
        var command = SceneTransformCommand(kind: kind, layerID: layerID, directory: session.libraryDirectory.path,
                                            target: target, operationID: id)
        command.index = index
        session.performSceneRequest(command)
    }
}

struct OrderedTransformDraft: Identifiable {
    let id: String
    let layerID: String
    let original: SceneTransformOperation?
    var start: String
    var end: String
    var values: [Double]
    var componentMask: Int
    var mode: SceneTransformMode
    var acceleration: Double
    var usesCurve: Bool
    var curve: SceneCurve

    @MainActor
    init?(session: WorkbenchSession, target: SceneProperty, operation: SceneTransformOperation? = nil) {
        guard let clip = session.selectedSceneClip else { return nil }
        let position = min(clip.end.seconds, max(clip.start.seconds, session.projectTime))
        self.init(layerID: clip.id, operation: operation, start: MediaTimestamp(seconds: position),
                  end: MediaTimestamp(seconds: min(clip.end.seconds, position + 1)), values: target.values)
    }

    init(layerID: String, operation: SceneTransformOperation?, start: MediaTimestamp, end: MediaTimestamp, values: [Double]) {
        id = operation?.id ?? UUID().uuidString.lowercased()
        self.layerID = layerID
        original = operation
        self.start = SceneTransformTime.display(operation?.start ?? start)
        self.end = SceneTransformTime.display(operation?.end ?? end)
        self.values = operation?.values ?? values
        componentMask = operation?.componentMask ?? 0
        mode = operation?.mode ?? .interpolate
        acceleration = operation?.acceleration ?? 1
        usesCurve = operation?.curve != nil
        curve = operation?.curve ?? SceneCurve()
    }
}

struct OrderedTransformEditPanel: View {
    let session: WorkbenchSession
    let target: SceneProperty
    @State var draft: OrderedTransformDraft
    @State private var failure: String?
    @Environment(\.dismiss) private var dismiss

    private var colorMultiplier: Bool { draft.mode == .multiply && draft.values.count == 4 }
    private var canMultiply: Bool { target.property == "FONT_SIZE" || draft.values.count == 4 }
    private var allComponents: Int { (1 << draft.values.count) - 1 }

    init(session: WorkbenchSession, target: SceneProperty, draft: OrderedTransformDraft) {
        self.session = session
        self.target = target
        _draft = State(initialValue: draft)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section("时间") {
                    TextField("开始时间", text: $draft.start).keyboardType(.numbersAndPunctuation)
                    TextField("结束时间", text: $draft.end).keyboardType(.numbersAndPunctuation)
                }
                Section("目标值") {
                    if canMultiply {
                        Picker("变换模式", selection: Binding(get: { draft.mode }, set: changeMode)) {
                            ForEach(SceneTransformMode.allCases) { mode in Text(modeLabel(mode)).tag(mode) }
                        }
                    }
                    ForEach(draft.values.indices.filter { !colorMultiplier || $0 == 3 }, id: \.self) { index in
                        HStack {
                            if draft.values.count > 1, !colorMultiplier {
                                Toggle(componentName(index), isOn: componentBinding(index))
                                    .toggleStyle(.switch)
                            } else {
                                Text(componentName(index))
                            }
                            TextField(componentName(index), value: $draft.values[index], format: .number.grouping(.never))
                                .keyboardType(.numbersAndPunctuation)
                                .multilineTextAlignment(.trailing)
                        }
                    }
                }
                Section("插值") {
                    Toggle("自定义曲线", isOn: $draft.usesCurve)
                    if draft.usesCurve {
                        Picker("插值", selection: $draft.curve.interpolation) {
                            ForEach(SceneInterpolation.allCases) { interpolation in
                                Text(interpolation.title).tag(interpolation)
                            }
                        }
                        if draft.curve.interpolation == .power {
                            numericField("指数", value: $draft.curve.exponent)
                        }
                        numericField("曲线起点", value: $draft.curve.start)
                        numericField("曲线终点", value: $draft.curve.end)
                        Toggle("反向曲线", isOn: $draft.curve.reverse)
                    } else {
                        numericField("加速指数", value: $draft.acceleration)
                    }
                }
                if let failure { Text(failure).foregroundStyle(.red) }
            }
            .navigationTitle(draft.original == nil ? "新增有序变换" : "编辑有序变换")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存", action: save).accessibilityIdentifier("scene.transform.save")
                }
            }
        }
    }

    private func numericField(_ title: LocalizedStringKey, value: Binding<Double>) -> some View {
        LabeledContent(title) {
            TextField(title, value: value, format: .number.grouping(.never))
                .keyboardType(.numbersAndPunctuation)
                .multilineTextAlignment(.trailing)
        }
    }

    private func componentName(_ index: Int) -> LocalizedStringKey {
        if draft.values.count == 4 { return ["R", "G", "B", "A"][index] }
        if draft.values.count > 1 { return ["X", "Y", "Z"][index] }
        return "数值"
    }

    private func componentBinding(_ index: Int) -> Binding<Bool> {
        Binding(get: { draft.componentMask == 0 || draft.componentMask & (1 << index) != 0 }, set: { enabled in
            let bit = 1 << index
            let mask = draft.componentMask == 0 ? allComponents : draft.componentMask
            let changed = enabled ? mask | bit : mask & ~bit
            if changed != 0 { draft.componentMask = changed == allComponents ? 0 : changed }
        })
    }

    private func changeMode(_ mode: SceneTransformMode) {
        guard mode != draft.mode else { return }
        draft.mode = mode
        if mode == .multiply {
            if draft.values.count == 4 {
                for index in 0..<3 { draft.values[index] = 1 }
                draft.componentMask = 8
            } else {
                draft.values[0] = 1
            }
        }
    }

    private func save() {
        guard session.selectedSceneLayerID == draft.layerID else {
            failure = String(localized: "片段已变更，请重新打开有序变换。")
            return
        }
        let original = draft.original
        let start = original.flatMap { SceneTransformTime.display($0.start) == draft.start ? $0.start : nil } ?? SceneTransformTime.parse(draft.start)
        let end = original.flatMap { SceneTransformTime.display($0.end) == draft.end ? $0.end : nil } ?? SceneTransformTime.parse(draft.end)
        guard let start, let end else {
            failure = String(localized: "请输入时间码或有理秒，例如 00:01.250 或 5/4。")
            return
        }
        var command = SceneTransformCommand(kind: original == nil ? "sceneAddTransform" : "sceneUpdateTransform",
                                            layerID: draft.layerID, directory: session.libraryDirectory.path,
                                            target: target, operationID: draft.id)
        if start != original?.start { command.start = start }
        if end != original?.end { command.end = end }
        if draft.values != original?.values { command.values = draft.values }
        if draft.componentMask != original?.componentMask { command.componentMask = draft.componentMask }
        if draft.mode != original?.mode { command.mode = draft.mode }
        if draft.acceleration != original?.acceleration { command.acceleration = draft.acceleration }
        if draft.usesCurve, draft.curve != original?.curve { command.curve = draft.curve }
        if !draft.usesCurve, original?.curve != nil { command.clearCurve = true }
        if session.performSceneRequest(command) {
            dismiss()
        } else {
            failure = session.errorMessage
            session.errorMessage = nil
        }
    }
}

private func modeLabel(_ mode: SceneTransformMode) -> LocalizedStringKey {
    switch mode {
    case .interpolate: "插值到目标值"
    case .multiply: "乘以系数"
    }
}
