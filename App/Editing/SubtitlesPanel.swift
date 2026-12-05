import SwiftUI

struct SubtitlesPanel: View {
    let session: WorkbenchSession
    @State private var askingTrackName = false
    @State private var trackName = ""

    var body: some View {
        VStack(spacing: 0) {
            PanelHeader(title: "字幕", icon: "captions.bubble") {
                if let current = session.track {
                    Menu {
                        ForEach(session.snapshot?.tracks ?? []) { track in
                            Button(track.name, systemImage: track.id == current.id ? "checkmark" : "captions.bubble") {
                                session.select(track: track)
                            }
                        }
                        Button("新建轨道", systemImage: "plus") { askingTrackName = true }
                    } label: {
                        Label(current.name, systemImage: "line.3.horizontal.decrease")
                            .labelStyle(.titleAndIcon)
                            .font(.caption)
                            .lineLimit(1)
                    }
                }
                if session.track == nil {
                    Button("新建轨道", systemImage: "rectangle.stack.badge.plus") { askingTrackName = true }
                        .labelStyle(.iconOnly)
                }
                Button("添加字幕", systemImage: "plus") { session.addCue() }
                    .labelStyle(.iconOnly)
                    .accessibilityIdentifier("subtitles.add")
            }
            .buttonStyle(.borderless)
            if let track = session.track, !track.cues.isEmpty {
                cueList(track)
            } else {
                ContentUnavailableView {
                    Label("暂无字幕", systemImage: "captions.bubble")
                } actions: {
                    Button("添加字幕") { session.addCue() }
                        .accessibilityIdentifier("subtitles.add.empty")
                }
                .frame(maxHeight: .infinity)
            }
            if let cue = session.cue {
                Divider().overlay(WorkbenchTheme.separator)
                SubtitleCueEditor(session: session, cue: cue)
                    .id(cue.id)
            }
        }
        .accessibilityIdentifier("workbench.subtitles")
        .alert("新建轨道", isPresented: $askingTrackName) {
            TextField("轨道名称", text: $trackName)
            Button("创建") {
                let name = trackName.trimmingCharacters(in: .whitespacesAndNewlines)
                if !name.isEmpty { session.addTrack(named: name) }
                trackName = ""
            }
            Button("取消", role: .cancel) { trackName = "" }
        }
    }

    private func cueList(_ track: SubtitleTrack) -> some View {
        ScrollViewReader { reader in
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(Array(track.cues.enumerated()), id: \.element.id) { index, cue in
                        let selected = cue.id == session.cueID
                        Button {
                            session.select(cue: cue, track: track)
                        } label: {
                            HStack(spacing: 9) {
                                Text(String(format: "%02d", index + 1))
                                    .frame(width: 24, alignment: .leading)
                                    .foregroundStyle(.secondary)
                                Text(cue.start.display)
                                    .frame(minWidth: 73, alignment: .leading)
                                    .foregroundStyle(selected ? WorkbenchTheme.accent : .secondary)
                                Text(cue.text.isEmpty ? "空字幕" : cue.text)
                                    .font(.subheadline)
                                    .lineLimit(2)
                                Spacer(minLength: 0)
                            }
                            .font(.system(.caption, design: .monospaced))
                            .padding(.horizontal, 9)
                            .frame(minHeight: 36)
                            .background(selected ? WorkbenchTheme.accent.opacity(0.13) : .clear)
                            .overlay(alignment: .leading) {
                                if selected {
                                    Rectangle().fill(WorkbenchTheme.accent).frame(width: 2)
                                }
                            }
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .contextMenu {
                            Button("删除字幕", systemImage: "trash", role: .destructive) { session.removeCue(cue) }
                        }
                        .accessibilityAddTraits(selected ? .isSelected : [])
                        .id(cue.id)
                        Divider().overlay(WorkbenchTheme.separator.opacity(0.55))
                    }
                }
            }
            .onChange(of: session.cueID) { _, next in
                if let next { reader.scrollTo(next, anchor: .center) }
            }
        }
    }
}
