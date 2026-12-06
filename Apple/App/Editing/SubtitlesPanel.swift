import SwiftUI

struct SubtitlesPanel: View {
    let session: WorkbenchSession
    let keyboard: WorkbenchKeyboardInteraction
    var onSelectCue: ((SubtitleCue?) -> Void)?

    @State private var askingTrackName = false
    @State private var trackName = ""
    @State private var showingDetails = false
    @State private var showingAutoTiming = false
    @State private var filter = SubtitleTagFilter.all
    @State private var multiSelect = false
    @State private var selection = Set<String>()
    @State private var editingRow: String?
    @State private var requestedFocus: String?
    @State private var timingFocusRows = Set<String>()
    @State private var shift = ""
    @State private var shiftingCues: [SubtitleCue] = []
    @State private var askingShift = false
    @State private var wideRows = false
    @State private var clipFocusRequest = 0
    @State private var trackDialogs = TrackManagementDialogs()

    private var tags: [SubtitleColorTag] { session.snapshot?.colorTags ?? [] }
    private var showTimes: Binding<Bool> { displayPreference("SubtitleListHideTimes") }
    private var showDuration: Binding<Bool> { displayPreference("SubtitleListHideDuration") }
    private var visibleCues: [SubtitleCue] { (session.track?.cues ?? []).filter { filter.matches($0) } }
    private var selectedCues: [SubtitleCue] {
        visibleCues.filter { multiSelect ? selection.contains($0.id) : $0.id == session.cueID }
    }
    private var focusedCue: SubtitleCue? { selectedCues.first { $0.id == session.cueID } ?? selectedCues.first }
    private var panelShortcutsEnabled: Bool {
        !showingDetails && !showingAutoTiming && !askingShift && !askingTrackName &&
            trackDialogs.rename == nil && trackDialogs.delete == nil && !session.isSavingProject
    }
    private var clipShortcutsEnabled: Bool { panelShortcutsEnabled && editingRow == nil && timingFocusRows.isEmpty }

    private var subtitleShortcutActions: [MobileShortcut: () -> Void] {
        guard panelShortcutsEnabled else { return [:] }
        var actions: [MobileShortcut: () -> Void] = [.addSubtitle: addSubtitle]
        if clipShortcutsEnabled, !selectedCues.isEmpty, !session.clipTrackState.timelineHasKeyboardFocus {
            actions[.deleteSubtitle] = { delete(selectedCues) }
        }
        if let cue = focusedCue {
            actions[.subtitleDetails] = { openDetails(cue) }
            if selectedCues.count == 1 {
                actions[.splitSubtitle] = { session.splitSubtitle(cue) }
            }
        }
        if selectedCues.count >= 2 { actions[.mergeSubtitle] = mergeSelection }
        return actions
    }

    var body: some View {
        VStack(spacing: 0) {
            toolbar
            if let track = session.track, !visibleCues.isEmpty {
                cueList(track)
            } else {
                ContentUnavailableView {
                    Label(filter == .all ? "暂无字幕" : "没有符合筛选条件的字幕", systemImage: "captions.bubble")
                } actions: {
                    if filter == .all {
                        Button("添加字幕", action: addSubtitle)
                            .accessibilityIdentifier("subtitles.add.empty")
                    } else {
                        Button("显示全部字幕") { setFilter(.all) }
                    }
                }
                .frame(maxHeight: .infinity)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .modifier(ToolbarToolTipOverlay(placement: .below))
        .onGeometryChange(for: Bool.self) { $0.size.width >= 500 } action: { wideRows = $0 }
        .accessibilityIdentifier("workbench.subtitles")
        .background {
            ClipShortcutResponder(keyboard: keyboard, focusRequest: clipFocusRequest, enabled: clipShortcutsEnabled,
                                  shortcuts: ClipHardwareShortcuts(),
                                  copy: selectedCues.isEmpty ? nil : { copyRows(selectedCues, primary: focusedCue) },
                                  paste: session.canPasteClips ? { _ = session.pasteClips() } : nil,
                                  subtitleActions: subtitleShortcutActions)
                .frame(width: 0, height: 0)
                .accessibilityHidden(true)
        }
        .onChange(of: session.trackID) { _, _ in
            selection.removeAll()
            editingRow = nil
            requestedFocus = nil
            timingFocusRows.removeAll()
        }
        .onChange(of: session.clipTrackState.pasteGeneration) {
            guard let pasted = session.snapshot?.pastedClips else { return }
            let layers = Set(pasted.layerIds)
            let ids = session.track?.cues.filter { layers.contains($0.layerId) }.map(\.id) ?? []
            filter = .all
            selection = Set(ids)
            multiSelect = ids.count > 1
            editingRow = nil
            requestedFocus = nil
            timingFocusRows.removeAll()
        }
        .onChange(of: tags) { _, current in
            if case let .tag(id) = filter, !current.contains(where: { $0.id == id }) { setFilter(.all) }
        }
        .alert("新建轨道", isPresented: $askingTrackName) {
            TextField("轨道名称", text: $trackName)
            Button("创建") {
                let name = trackName.trimmingCharacters(in: .whitespacesAndNewlines)
                if !name.isEmpty { session.addTrack(named: name) }
                trackName = ""
            }
            Button("取消", role: .cancel) { trackName = "" }
        }
        .alert("平移选中字幕", isPresented: $askingShift) {
            TextField("毫秒", text: $shift)
                .keyboardType(.numbersAndPunctuation)
            Button("移动", action: commitShift)
            Button("取消", role: .cancel) {}
        } message: {
            Text("输入偏移量，正数向后移动，负数向前移动。")
        }
        .trackManagementDialogs(session: session, state: $trackDialogs)
        .sheet(isPresented: $showingAutoTiming) { KoumoriTimingPanel(session: session) }
        .sheet(isPresented: $showingDetails) {
            NavigationStack {
                if let cue = session.cue {
                    RichSubtitleEditor(session: session, cue: cue)
                        .id(cue.id)
                        .navigationTitle("字幕详情")
                        .navigationBarTitleDisplayMode(.inline)
                        .toolbar {
                            ToolbarItem(placement: .confirmationAction) {
                                Button("完成") {
                                    if session.commitSubtitleDraft(cue) { showingDetails = false }
                                }
                            }
                        }
                }
            }
        }
    }

    private var toolbar: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 9) {
                toolbarTrack
                filterMenu
                Spacer(minLength: 2)
                addButton
                deleteButton.modifier(ToolbarToolTipSource(label: "删除字幕"))
                splitButton.modifier(ToolbarToolTipSource(label: "在播放头拆分字幕"))
                mergeButton.modifier(ToolbarToolTipSource(label: "合并字幕"))
                detailsButton.modifier(ToolbarToolTipSource(label: "字幕详情"))
                Button("显示时间", systemImage: showTimes.wrappedValue ? "clock.fill" : "clock") { showTimes.wrappedValue.toggle() }
                    .modifier(ToolbarToolTipSource(label: "显示时间"))
                Button("显示时长", systemImage: showDuration.wrappedValue ? "timer.circle.fill" : "timer") {
                    showDuration.wrappedValue.toggle()
                }
                .modifier(ToolbarToolTipSource(label: "显示时长"))
                moreMenu(showPrimary: false)
            }
            .fixedSize(horizontal: true, vertical: false)
            HStack(spacing: 10) {
                toolbarTrack
                filterMenu
                Spacer(minLength: 2)
                addButton
                moreMenu(showPrimary: true)
            }
        }
        .labelStyle(.iconOnly)
        .buttonStyle(.borderless)
        .font(.subheadline)
        .padding(.horizontal, 10)
        .frame(maxWidth: .infinity, minHeight: 42, alignment: .leading)
        .background(WorkbenchTheme.inset)
        .overlay(alignment: .bottom) { Divider() }
        .accessibilityIdentifier("subtitles.toolbar")
    }

    private var toolbarTrack: some View {
        Menu {
            ForEach(session.snapshot?.tracks ?? []) { track in
                Button(track.name, systemImage: track.id == session.trackID ? "checkmark" : "captions.bubble") {
                    if commitFocused() {
                        session.clipTrackState.clearClipSelection()
                        session.select(track: track)
                        clipFocusRequest &+= 1
                    }
                }
            }
            if let id = session.trackID, let target = session.trackManagementTarget(id) {
                Menu("管理当前轨道", systemImage: "slider.horizontal.3") {
                    TrackManagementMenu(target: target) { action, track in
                        if commitFocused() { trackDialogs.perform(action, target: track, session: session) }
                    }
                }
                .disabled(session.isSavingProject)
            }
            Button("新建轨道", systemImage: "plus") { askingTrackName = true }
        } label: {
            Label(session.track?.name ?? "字幕轨道", systemImage: "captions.bubble")
                .labelStyle(.titleAndIcon)
                .font(.caption.weight(.semibold))
                .lineLimit(1)
                .frame(maxWidth: 116, alignment: .leading)
        }
        .accessibilityIdentifier("subtitles.track")
        .modifier(ToolbarToolTipSource(label: "字幕轨道"))
    }

    private var addButton: some View {
        Button("添加字幕", systemImage: "plus", action: addSubtitle)
            .accessibilityIdentifier("subtitles.add")
            .modifier(ToolbarToolTipSource(label: "添加字幕"))
    }

    private var filterMenu: some View {
        Menu {
            Button("所有字幕", systemImage: filter == .all ? "checkmark" : "line.3.horizontal.decrease") { setFilter(.all) }
            Button("未标记", systemImage: filter == .untagged ? "checkmark" : "tag.slash") { setFilter(.untagged) }
            ForEach(tags) { tag in
                Button(tag.name, systemImage: filter == .tag(tag.id) ? "checkmark" : "tag") { setFilter(.tag(tag.id)) }
            }
        } label: {
            Label("颜色标签筛选", systemImage: filter == .all ? "line.3.horizontal.decrease.circle" : "line.3.horizontal.decrease.circle.fill")
        }
        .accessibilityIdentifier("subtitles.filter")
        .modifier(ToolbarToolTipSource(label: "颜色标签筛选"))
    }

    private var deleteButton: some View {
        Button("删除字幕", systemImage: "trash", role: .destructive) { delete(selectedCues) }
            .disabled(selectedCues.isEmpty)
    }

    private var splitButton: some View {
        Button("在播放头拆分字幕", systemImage: "scissors") {
            if let cue = focusedCue { session.splitSubtitle(cue) }
        }
        .disabled(selectedCues.count != 1)
        .accessibilityIdentifier("subtitles.split")
    }

    private var mergeButton: some View {
        Button("合并字幕", systemImage: "arrow.triangle.merge", action: mergeSelection)
            .disabled(selectedCues.count < 2)
            .accessibilityIdentifier("subtitles.merge")
    }

    private var detailsButton: some View {
        Button("字幕详情", systemImage: "character.textbox") {
            if let cue = focusedCue { openDetails(cue) }
        }
        .disabled(focusedCue == nil)
        .accessibilityIdentifier("subtitles.details")
    }

    private func moreMenu(showPrimary: Bool) -> some View {
        Menu {
            Button(multiSelect ? "结束多选" : "多选字幕", systemImage: "checklist") { toggleMultiSelect() }
            Button("自动打轴", systemImage: "wand.and.stars") {
                if commitFocused() { showingAutoTiming = true }
            }
            .disabled(!session.media.hasAudio)
            .accessibilityIdentifier("subtitles.autoTiming")
            if showPrimary {
                deleteButton
                splitButton
                mergeButton
                detailsButton
                Divider()
                Toggle("显示时间", isOn: showTimes)
                Toggle("显示时长", isOn: showDuration)
            }
            Button("全选可见字幕", systemImage: "checkmark.circle") {
                if commitFocused() {
                    multiSelect = true
                    selection = Set(visibleCues.map(\.id))
                    rememberSelectedRows()
                    clipFocusRequest &+= 1
                }
            }
            .disabled(visibleCues.isEmpty)
            clipActions(selectedCues, primary: focusedCue)
            Button("平移字幕", systemImage: "arrow.left.and.right") { startShift(selectedCues) }
                .disabled(selectedCues.isEmpty)
            tagMenu(selectedCues).disabled(selectedCues.isEmpty)
        } label: {
            Label(multiSelect ? "已选 \(selectedCues.count) 项" : "字幕工具", systemImage: multiSelect ? "checklist.checked" : "ellipsis.circle")
        }
        .accessibilityIdentifier("subtitles.tools")
        .modifier(ToolbarToolTipSource(label: "字幕工具"))
    }

    private func tagMenu(_ cues: [SubtitleCue]) -> some View {
        Menu {
            Button("清除标签", systemImage: "tag.slash") { session.tagSubtitles(cues, tag: nil) }
            ForEach(availableTags) { tag in
                Button(tag.name, systemImage: "tag") { session.tagSubtitles(cues, tag: tag) }
                    .tint(StyleColor.color(tag.colorHex))
            }
        } label: {
            Label("颜色标签", systemImage: "tag")
        }
    }

    private var availableTags: [SubtitleColorTag] {
        let personal = MobileSettings.shared.colorTags.map { SubtitleColorTag(id: $0.id, name: $0.name, colorHex: $0.color) }
        let defaults = personal.isEmpty ? SubtitleColorTag.defaults : personal
        return tags + defaults.filter { choice in
            !tags.contains { $0.id == choice.id || ($0.colorHex == choice.colorHex && $0.name == choice.name) }
        }
    }

    private func cueList(_ track: SubtitleTrack) -> some View {
        let rows = visibleCues
        let selectedIDs = multiSelect ? selection : Set([session.cueID].compactMap { $0 })
        let indexedTags = Dictionary(uniqueKeysWithValues: tags.map { ($0.id, $0) })
        return ScrollViewReader { reader in
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(Array(rows.enumerated()), id: \.element.id) { index, cue in
                        SubtitleCueEditor(
                            session: session, cue: cue, index: index + 1, selected: selectedIDs.contains(cue.id),
                            editing: editingRow == cue.id && !multiSelect, focus: requestedFocus == cue.id,
                            multiSelect: multiSelect, showTimes: showTimes.wrappedValue, showDuration: showDuration.wrappedValue,
                            wide: wideRows, tag: cue.colorTagId.flatMap { indexedTags[$0] },
                            select: { select(cue, in: track) },
                            beginEditing: { beginEditing(cue, in: track) },
                            endEditing: { endEditing(cue) },
                            advance: { advance(after: cue, in: track) },
                            timingFocusChanged: { focused in
                                if focused { timingFocusRows.insert(cue.id) }
                                else { timingFocusRows.remove(cue.id) }
                            }
                        )
                        .contextMenu {
                            clipActions(contextCues(for: cue), primary: cue)
                            Button("字幕详情", systemImage: "character.textbox") { openDetails(cue) }
                            Button("平移字幕", systemImage: "arrow.left.and.right") { startShift(contextCues(for: cue)) }
                            tagMenu(contextCues(for: cue))
                            Button("删除字幕", systemImage: "trash", role: .destructive) { delete(contextCues(for: cue)) }
                        }
                        .id(cue.id)
                        Divider().overlay(WorkbenchTheme.separator.opacity(0.55))
                    }
                }
            }
            .scrollDismissesKeyboard(.interactively)
            .onChange(of: session.cueID) { _, next in
                if let next, editingRow != next, visibleCues.contains(where: { $0.id == next }) {
                    reader.scrollTo(next, anchor: .center)
                }
            }
            .onChange(of: requestedFocus) { _, next in
                if let next { reader.scrollTo(next) }
            }
        }
    }

    private func select(_ cue: SubtitleCue, in track: SubtitleTrack) {
        if multiSelect {
            if selection.remove(cue.id) == nil {
                selection.insert(cue.id)
                session.select(cue: cue, track: track)
            }
            rememberSelectedRows()
            onSelectCue?(focusedCue)
        } else {
            if session.cueID != cue.id {
                guard commitFocused() else { return }
                editingRow = nil
                requestedFocus = nil
                session.clipTrackState.clearClipSelection()
                session.select(cue: cue, track: track)
            }
            onSelectCue?(cue)
        }
        if editingRow == nil { clipFocusRequest &+= 1 }
    }

    private func beginEditing(_ cue: SubtitleCue, in track: SubtitleTrack) {
        if multiSelect { select(cue, in: track); return }
        guard commitFocused() else { return }
        if session.cueID != cue.id { session.select(cue: cue, track: track) }
        onSelectCue?(cue)
        editingRow = cue.id
        requestedFocus = cue.id
    }

    private func endEditing(_ cue: SubtitleCue) {
        if session.commitSubtitleDraft(cue), editingRow == cue.id {
            editingRow = nil
            requestedFocus = nil
        }
    }

    private func advance(after cue: SubtitleCue, in track: SubtitleTrack) {
        guard session.commitSubtitleDraft(cue),
              let index = visibleCues.firstIndex(where: { $0.id == cue.id }) else { return }
        guard visibleCues.indices.contains(index + 1) else {
            editingRow = nil
            requestedFocus = nil
            return
        }
        beginEditing(visibleCues[index + 1], in: track)
    }

    private func setFilter(_ value: SubtitleTagFilter) {
        if commitFocused() {
            filter = value
            selection.removeAll()
            session.clipTrackState.clearClipSelection()
            editingRow = nil
            requestedFocus = nil
        }
    }

    private func toggleMultiSelect() {
        guard commitFocused() else { return }
        if !multiSelect, let id = session.cueID { selection = [id] }
        if multiSelect { selection.removeAll() }
        editingRow = nil
        requestedFocus = nil
        multiSelect.toggle()
        if multiSelect { rememberSelectedRows() }
        else { session.clipTrackState.clearClipSelection() }
        clipFocusRequest &+= 1
    }

    private func commitFocused() -> Bool {
        guard let editingRow, let cue = session.track?.cues.first(where: { $0.id == editingRow }) else { return true }
        return session.commitSubtitleDraft(cue)
    }

    private func contextCues(for cue: SubtitleCue) -> [SubtitleCue] {
        selectedCues.contains(where: { $0.id == cue.id }) ? selectedCues : [cue]
    }

    @ViewBuilder
    private func clipActions(_ cues: [SubtitleCue], primary: SubtitleCue?) -> some View {
        Button("复制片段", systemImage: "doc.on.doc") { copyRows(cues, primary: primary) }
            .disabled(cues.isEmpty || session.isSavingProject)
        Button("在播放头粘贴片段", systemImage: "document.on.clipboard") {
            if commitFocused() { session.pasteClips() }
        }
        .disabled(!session.canPasteClips)
    }

    private func copyRows(_ cues: [SubtitleCue], primary: SubtitleCue?) {
        guard let primary = primary ?? cues.first else { return }
        session.copyClips(Set(cues.map(\.layerId)), primary: primary.layerId, referenceTrackID: session.trackID)
    }

    private func rememberSelectedRows() {
        if let primary = focusedCue {
            if session.cueID != primary.id {
                session.sceneLayerID = nil
                session.cueID = primary.id
            }
            session.rememberClipSelection(Set(selectedCues.map(\.layerId)), primary: primary.layerId)
        } else {
            session.clipTrackState.clearClipSelection()
        }
    }

    private func addSubtitle() {
        guard commitFocused() else { return }
        setFilter(.all)
        multiSelect = false
        let previous = session.cueID
        session.addCue()
        if let cue = session.cue, let track = session.track, cue.id != previous {
            beginEditing(cue, in: track)
        }
    }

    private func delete(_ cues: [SubtitleCue]) {
        if session.removeSubtitles(cues) {
            selection.removeAll()
            if cues.contains(where: { $0.id == editingRow }) { editingRow = nil; requestedFocus = nil }
        }
    }

    private func mergeSelection() {
        if session.mergeSubtitles(selectedCues) {
            selection = Set([session.cueID].compactMap { $0 })
        }
    }

    private func openDetails(_ cue: SubtitleCue) {
        guard commitFocused() else { return }
        session.cueID = cue.id
        requestedFocus = nil
        editingRow = nil
        showingDetails = true
    }

    private func startShift(_ cues: [SubtitleCue]) {
        guard commitFocused() else { return }
        shiftingCues = cues
        shift = ""
        askingShift = true
    }

    private func commitShift() {
        guard let value = Int64(shift.trimmingCharacters(in: .whitespacesAndNewlines)) else {
            session.errorMessage = "请输入整数毫秒。"
            return
        }
        session.shiftSubtitles(shiftingCues, milliseconds: value)
        shiftingCues = []
    }

    private func displayPreference(_ path: String) -> Binding<Bool> {
        let settings = MobileSettings.shared
        return Binding(get: { !(settings.value(path)?.boolean ?? false) }, set: { settings.set(path, .bool(!$0)) })
    }
}

private enum SubtitleTagFilter: Equatable {
    case all
    case untagged
    case tag(String)

    func matches(_ cue: SubtitleCue) -> Bool {
        switch self {
        case .all: true
        case .untagged: cue.colorTagId == nil
        case let .tag(id): cue.colorTagId == id
        }
    }
}
