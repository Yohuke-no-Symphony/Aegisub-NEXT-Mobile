import SwiftUI

struct KaraokeTimingEditor: View {
    let session: WorkbenchSession
    let cue: SubtitleCue
    @Bindable var workspace: KaraokeEditorWorkspace
    let onExpand: (() -> Void)?

    @State private var editingID: String?
    @State private var creationRange: NSRange?
    @State private var creationText = ""
    @State private var creationStart = ""
    @State private var creationEnd = ""
    private var clips: [SubtitleKaraokeClip] { cue.karaoke ?? [] }
    private var selected: SubtitleKaraokeClip? { clips.first { $0.id == workspace.primary } }
    private var range: NSRange { session.richSelection(for: cue) }
    private var text: String { session.draftText(for: cue) }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text("卡拉 OK").font(.subheadline.weight(.semibold))
                Spacer(minLength: 4)
                Button(clips.isEmpty ? "启用" : "停用", systemImage: "music.note") {
                    var command = EngineCommand(kind: "toggleKaraoke", id: cue.id)
                    command.isEnabled = clips.isEmpty
                    apply(command)
                }
                .disabled(text.isEmpty)
                .accessibilityIdentifier("subtitles.karaoke.toggle")
                if let onExpand {
                    Button("展开卡拉 OK 编辑", systemImage: "arrow.up.left.and.arrow.down.right", action: onExpand)
                        .labelStyle(.iconOnly)
                        .frame(minWidth: 36, minHeight: 44)
                        .accessibilityIdentifier("subtitles.karaoke.expand")
                }
            }
            if !clips.isEmpty {
                toolbar
                KaraokeTimingAxis(cue: cue, draftText: text, workspace: workspace, expanded: onExpand == nil,
                                  editingID: $editingID, select: select, apply: apply) { clip in
                    KaraokeClipInspector(session: session, cue: cue, clip: clip, linked: workspace.linked, close: { editingID = nil })
                }
                if onExpand == nil {
                    Text("长按词块左半边调整起点，右半边调整终点。")
                        .font(.caption).foregroundStyle(.secondary)
                }
            } else {
                Button("选区计时", systemImage: "plus.circle", action: beginCreation)
                    .disabled(!workspace.canCreate(range, text: text, cue: cue))
                    .accessibilityIdentifier("subtitles.karaoke.add")
                if let inactive = cue.inactiveKaraoke, !inactive.isEmpty {
                    Text("已停用 · \(inactive.count) 组计时").font(.caption).foregroundStyle(.secondary)
                }
            }
        }
        .buttonStyle(.borderless)
        .font(.subheadline)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("subtitles.karaoke.editor")
        .onChange(of: cue, initial: true) { _, current in
            workspace.synchronize(with: current)
            if let editingID, !clips.contains(where: { $0.id == editingID }) { self.editingID = nil }
        }
        .onChange(of: workspace.primary) { _, _ in session.media.stopKaraokeAudition() }
        .onChange(of: workspace.loop) { _, value in session.media.setKaraokeLooping(value) }
        .alert("添加选区计时", isPresented: Binding(get: { creationRange != nil }, set: { if !$0 { creationRange = nil } }), presenting: creationRange) { selectedRange in
            TextField("相对起点", text: $creationStart).keyboardType(.numbersAndPunctuation)
            TextField("相对终点", text: $creationEnd).keyboardType(.numbersAndPunctuation)
            Button("新增") { createClip(selectedRange) }
            Button("取消", role: .cancel) {}
        } message: { _ in
            Text(verbatim: creationText)
        }
    }

    private var toolbar: some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 40, maximum: 54), spacing: 2)], alignment: .leading, spacing: 0) {
            action(session.media.isAuditioningKaraoke ? "停止试听" : "试听", session.media.isAuditioningKaraoke ? "stop.fill" : "play.fill", "play") {
                if session.media.isAuditioningKaraoke { session.media.stopKaraokeAudition() }
                else { session.auditionKaraoke(cue: cue, clip: selected, loop: workspace.loop) }
            }.disabled(!session.canAuditionSubtitle)
            toggle("循环试听", "repeat", "loop", $workspace.loop)
            toggle("计时吸附", "arrow.right.to.line", "snap", $workspace.snap)
            toggle("显示时长", "clock", "durationLabels", $workspace.showDurations)
            toggle("联动", "link", "linked", $workspace.linked)
            action("选区计时", "plus.circle", "add", beginCreation)
                .disabled(!workspace.canCreate(range, text: text, cue: cue))
            if cue.inactiveKaraoke?.isEmpty == false {
                action("恢复已停用计时", "arrow.uturn.backward.circle", "restore") {
                    var command = EngineCommand(kind: "toggleKaraoke", id: cue.id)
                    command.isEnabled = true
                    apply(command)
                }
            }
            action("精确编辑计时", "slider.horizontal.3", "precision") { editingID = selected?.id }
                .disabled(selected == nil)
            toggle("多选计时组", "checklist", "multiSelect", $workspace.multiSelect)
            action("按字符拆分", "arrow.triangle.branch", "split") {
                if let selected { apply(EngineCommand(kind: "splitKaraokeClip", id: cue.id, karaokeClipId: selected.id)) }
            }.disabled(selected.flatMap { Range($0.range, in: cue.text) }.map { cue.text[$0].count < 2 } ?? true)
            action("合并选中计时组", "arrow.triangle.merge", "merge", merge)
                .disabled(!workspace.canMerge(clips))
            action("适配整句", "arrow.left.and.right.square", "fit") { workspace.viewport = KaraokeAxisViewport() }
            action("重新生成逐字计时", "arrow.clockwise", "generate") {
                apply(EngineCommand(kind: "generateKaraokeTiming", id: cue.id))
            }
        }
    }

    private func action(_ title: LocalizedStringKey, _ image: String, _ id: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(title, systemImage: image).labelStyle(.iconOnly)
                .frame(maxWidth: .infinity, minHeight: 44)
                .contentShape(Rectangle())
        }
        .accessibilityIdentifier("subtitles.karaoke.\(id)")
    }

    private func toggle(_ title: LocalizedStringKey, _ image: String, _ id: String, _ binding: Binding<Bool>) -> some View {
        action(title, image, id) { binding.wrappedValue.toggle() }
            .background(binding.wrappedValue ? WorkbenchTheme.accent.opacity(0.16) : .clear, in: .rect(cornerRadius: 5))
            .accessibilityAddTraits(binding.wrappedValue ? .isSelected : [])
    }

    private func select(_ clip: SubtitleKaraokeClip?, _ tapped: Bool) {
        guard session.commitSubtitleDraft(cue), let current = session.cue, current.id == cue.id else { return }
        let groups = current.karaoke ?? []
        let target = clip.flatMap { old in groups.first { $0.id == old.id } }
        let tappedSelected = target != nil && target?.id == workspace.primary
        let selection = workspace.select(target, among: groups, toggling: workspace.multiSelect && tapped,
                                         currentTextRange: session.richSelection(for: current))
        session.setRichSelection(selection, for: current)
        if tapped && !workspace.multiSelect && tappedSelected { editingID = target?.id }
    }

    private func apply(_ command: EngineCommand) {
        guard session.cue == cue else { return }
        if session.applySubtitleEdit(command, cue: cue) { session.media.stopKaraokeAudition() }
    }

    private func merge() {
        guard workspace.canMerge(clips) else { return }
        let ids = clips.filter { workspace.selection.contains($0.id) }.sorted { $0.startIndex < $1.startIndex }.map(\.id)
        var command = EngineCommand(kind: "mergeKaraokeClips", id: cue.id)
        command.ids = ids
        if session.applySubtitleEdit(command, cue: cue),
           let updated = session.cue, let merged = updated.karaoke?.first(where: { $0.id == ids.first }) {
            workspace.selection = [merged.id]
            workspace.primary = merged.id
            session.setRichSelection(merged.range, for: updated)
            session.media.stopKaraokeAudition()
        }
    }

    private func beginCreation() {
        let selectedRange = range
        guard session.commitSubtitleDraft(cue), let current = session.cue,
              workspace.canCreate(selectedRange, text: current.text, cue: current),
              let selected = Range(selectedRange, in: current.text) else { return }
        creationRange = selectedRange
        creationText = String(current.text[selected])
        let cursor = min(current.subtitleDuration, max(0, session.projectTime - current.start.seconds))
        creationStart = MediaTimestamp(seconds: cursor).display
        creationEnd = MediaTimestamp(seconds: max(cursor + 0.08, current.subtitleDuration)).display
    }

    private func createClip(_ selectedRange: NSRange) {
        guard selectedRange == range,
              let bounds = Range(selectedRange, in: cue.text), String(cue.text[bounds]) == creationText,
              workspace.canCreate(selectedRange, text: text, cue: cue),
              let begin = SceneTransformTime.parse(creationStart), let finish = SceneTransformTime.parse(creationEnd), begin.precedes(finish) else {
            session.errorMessage = String(localized: "请输入有效且递增的计时范围，并选择完整字符。", locale: MobileSettings.shared.locale)
            return
        }
        var command = EngineCommand(kind: "createKaraokeClip", id: cue.id)
        command.startIndex = selectedRange.location
        command.length = selectedRange.length
        command.start = begin
        command.end = finish
        if session.applySubtitleEdit(command, cue: cue), let current = session.cue,
           let clip = current.karaoke?.first(where: { $0.range == selectedRange }) {
            workspace.selection = [clip.id]
            workspace.primary = clip.id
            session.media.stopKaraokeAudition()
        }
    }
}
