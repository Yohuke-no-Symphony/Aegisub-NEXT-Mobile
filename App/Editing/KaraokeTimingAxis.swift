import SwiftUI

struct KaraokeTimingAxis: View {
    let cue: SubtitleCue
    let draftText: String
    let workspace: KaraokeEditorWorkspace
    let expanded: Bool
    @Environment(\.horizontalSizeClass) private var hostSizeClass
    @Binding var editingID: String?
    let select: (SubtitleKaraokeClip?, Bool) -> Void
    let apply: (EngineCommand) -> Void
    let inspector: (SubtitleKaraokeClip) -> KaraokeClipInspector
    @State private var drag: KaraokeAxisDrag?
    @State private var delta = KaraokeTimeMath.zero
    @State private var baseline: SubtitleCue?
    @State private var frozen: KaraokeAxisLayout?
    @State private var panOrigin: Double?
    @State private var measuredWidth = 1.0

    private var clips: [SubtitleKaraokeClip] { cue.karaoke ?? [] }
    private var offset: MediaTimestamp { cue.animationOffset ?? KaraokeTimeMath.zero }

    var body: some View {
        let geometry = frozen ?? layout(width: measuredWidth)
        VStack(spacing: 0) {
            ruler(geometry)
                .frame(height: 26)
                .overlay { input(geometry, rulerOnly: true) }
            Divider()
            ScrollViewReader { proxy in
                ScrollView(.vertical) {
                    ZStack(alignment: .topLeading) {
                        lanes(geometry)
                        ForEach(clips) { clip in
                            clipView(clip, layout: geometry)
                        }
                    }
                    .frame(width: measuredWidth, height: Double(geometry.laneCount) * KaraokeAxisLayout.laneHeight, alignment: .topLeading)
                    .overlay { input(geometry, rulerOnly: false) }
                    .clipped()
                }
                .scrollBounceBehavior(.basedOnSize)
                .onChange(of: workspace.primary) { _, id in
                    guard let id, let lane = geometry.lanes[id], frozen == nil else { return }
                    proxy.scrollTo(lane, anchor: .center)
                    if let clip = clips.first(where: { $0.id == id }) { reveal(clip, in: geometry) }
                }
            }
            .frame(height: Double(min(expanded ? 6 : 4, geometry.laneCount)) * KaraokeAxisLayout.laneHeight)
            if workspace.showDurations || drag != nil {
                durationLabels(geometry)
            }
        }
        .frame(maxWidth: .infinity)
        .onGeometryChange(for: Double.self) { $0.size.width } action: { measuredWidth = max(1, $0) }
        .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 6))
        .clipShape(.rect(cornerRadius: 6))
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("subtitles.karaoke.axis")
        .accessibilityAction(named: Text("取消全选")) { select(nil, true) }
        .onChange(of: cue) { _, _ in cancel() }
        .onChange(of: draftText) { _, _ in cancel() }
        .onChange(of: workspace.multiSelect) { _, _ in cancel() }
        .onChange(of: workspace.primary) { _, id in if let drag, id != drag.hit.clip.id { cancel() } }
        .onChange(of: workspace.linked) { _, _ in cancel() }
        .onChange(of: workspace.snap) { _, _ in cancel() }
        .onDisappear { cancel() }
    }

    private func layout(width: Double) -> KaraokeAxisLayout {
        KaraokeAxisLayout(width: width, clips: clips, offset: offset.seconds, duration: cue.subtitleDuration, viewport: workspace.viewport)
    }

    private func lanes(_ layout: KaraokeAxisLayout) -> some View {
        VStack(spacing: 0) {
            ForEach(0..<layout.laneCount, id: \.self) { lane in
                Rectangle()
                    .fill(lane.isMultiple(of: 2) ? Color.clear : WorkbenchTheme.separator.opacity(0.15))
                    .frame(height: KaraokeAxisLayout.laneHeight)
                    .id(lane)
            }
        }
        .overlay {
            Canvas { context, size in
                for seconds in [offset.seconds, offset.seconds + cue.subtitleDuration] {
                    let x = layout.x(seconds)
                    var path = Path()
                    path.move(to: .init(x: x, y: 0))
                    path.addLine(to: .init(x: x, y: size.height))
                    context.stroke(path, with: .color(.secondary.opacity(0.6)), style: StrokeStyle(lineWidth: 1, dash: [3, 3]))
                }
            }
        }
        .accessibilityHidden(true)
    }

    private func ruler(_ layout: KaraokeAxisLayout) -> some View {
        Canvas { context, size in
            var viewport = TimelineViewportState()
            viewport.scale = layout.scale
            let interval = viewport.rulerInterval
            let first = layout.origin - KaraokeAxisLayout.padding / layout.scale - offset.seconds
            let tick = ceil(first / interval) * interval
            for index in 0...Int(size.width / 64 + 2) {
                let time = tick + Double(index) * interval
                let x = layout.x(time + offset.seconds)
                var path = Path()
                path.move(to: .init(x: x, y: size.height - 5))
                path.addLine(to: .init(x: x, y: size.height))
                context.stroke(path, with: .color(.secondary), lineWidth: 1)
                let text = Text(verbatim: time.formatted(.number.precision(.fractionLength(0...4))) + " s")
                    .font(.caption2.monospacedDigit()).foregroundStyle(.secondary)
                context.draw(text, at: .init(x: x + 3, y: 2), anchor: .topLeading)
            }
        }
    }

    @ViewBuilder
    private func clipView(_ clip: SubtitleKaraokeClip, layout: KaraokeAxisLayout) -> some View {
        let primary = workspace.primary == clip.id
        let selected = workspace.selection.contains(clip.id)
        let adjustment = drag?.adjustment(for: clip, delta: delta) ?? (start: 0, end: 0)
        let box = layout.box(clip, adjustment: adjustment)
        if box.body.maxX >= 0, box.body.minX <= layout.width {
            let left = max(0, box.body.minX)
            let right = min(layout.width, box.body.maxX)
            let width = max(1, right - left)
            let color = selected ? WorkbenchTheme.accent : StyleColor.color(clip.colorHex)
            let title = workspace.text(for: clip, in: cue)
            let inspectorWidth: CGFloat? = hostSizeClass == .regular ? CGFloat(min(400, max(320, measuredWidth))) : nil
            let inspectorHeight: CGFloat? = hostSizeClass == .regular ? 480 : nil
            Button { select(clip, true) } label: {
                Text(verbatim: title).font(.caption.weight(.semibold))
                .lineLimit(1)
                .padding(.horizontal, 2)
                .frame(width: width, height: box.body.height)
                .background(color.opacity(selected ? 0.28 : 0.16))
                .overlay { RoundedRectangle(cornerRadius: 4).strokeBorder(color, lineWidth: primary ? 2 : 1) }
                .clipShape(.rect(cornerRadius: 4))
            }
            .buttonStyle(.plain)
            .popover(isPresented: Binding(get: { editingID == clip.id }, set: { shown in
                if !shown, editingID == clip.id { editingID = nil }
            })) {
                inspector(clip)
                    .frame(width: inspectorWidth, height: inspectorHeight)
                    .presentationCompactAdaptation(.sheet)
            }
            .accessibilityLabel(Text(verbatim: title))
            .accessibilityHint(Text("长按词块左半边调整起点，右半边调整终点。"))
            .accessibilityValue(Text(verbatim: workspace.intervalLabel(clip, in: cue)))
            .accessibilityAddTraits(selected ? .isSelected : [])
            .accessibilityIdentifier("subtitles.karaoke.clip.\(clip.startIndex)")
            .position(x: left + width / 2, y: box.body.midY)
            .zIndex(selected ? 1 : 0)
            if primary, !workspace.multiSelect {
                ForEach([box.left, box.right], id: \.self) { x in
                    Capsule().fill(WorkbenchTheme.accent)
                        .frame(width: drag?.hit.clip.id == clip.id && (drag?.hit.part == .start ? x == box.left : x == box.right) ? 6 : 3, height: 26)
                        .overlay { Capsule().strokeBorder(Color.primary.opacity(0.4), lineWidth: 1) }
                        .position(x: x, y: box.body.midY)
                }
                .zIndex(2)
                .accessibilityHidden(true)
            }
        }
    }

    private func durationLabels(_ layout: KaraokeAxisLayout) -> some View {
        let font = UIFont.monospacedDigitSystemFont(ofSize: 11, weight: .regular)
        var labels: [(id: String, text: String, left: Double, width: Double, row: Int)] = []
        for clip in clips {
            let shift = drag?.adjustment(for: clip, delta: delta) ?? (start: 0, end: 0)
            let body = layout.box(clip, adjustment: shift).body
            guard body.maxX >= 0, body.minX <= measuredWidth else { continue }
            let seconds = clip.end.seconds - clip.start.seconds + shift.end - shift.start
            let text = seconds.formatted(.number.precision(.fractionLength(0...7))) + " s"
            let width = ceil((text as NSString).size(withAttributes: [.font: font]).width) + 8
            let left = min(max(0, measuredWidth - width), max(0, body.midX - width / 2))
            labels.append((clip.id, text, left, width, 0))
        }
        labels.sort { ($0.left, $0.id) < ($1.left, $1.id) }
        var ends: [Double] = []
        for index in labels.indices {
            let label = labels[index]
            let row = ends.firstIndex { $0 + 3 <= label.left } ?? ends.count
            if row == ends.count { ends.append(label.left + label.width) }
            else { ends[row] = label.left + label.width }
            labels[index].row = row
        }
        return ScrollView(.vertical) {
            Canvas { context, _ in
                for label in labels {
                    let bounds = CGRect(x: label.left, y: Double(label.row) * 19 + 1, width: label.width, height: 17)
                    let text = Text(verbatim: label.text).font(.system(size: 11).monospacedDigit())
                    context.fill(Path(roundedRect: bounds, cornerRadius: 4), with: .color(WorkbenchTheme.separator.opacity(0.38)))
                    context.draw(text, at: CGPoint(x: bounds.midX, y: bounds.midY))
                }
            }
            .frame(height: Double(ends.count) * 19)
        }
        .frame(height: Double(min(4, ends.count)) * 19)
        .scrollBounceBehavior(.basedOnSize)
        .accessibilityHidden(true)
    }

    private func input(_ layout: KaraokeAxisLayout, rulerOnly: Bool) -> some View {
        KaraokeAxisInput(tap: { point in
            let target = rulerOnly ? nil : layout.hit(point, clips: clips)
            select(target?.clip, true)
        }, canHold: { point in
            !rulerOnly && !workspace.multiSelect && layout.hit(point, clips: clips) != nil
        }, beginHold: { point in
            guard !rulerOnly, !workspace.multiSelect, let hit = layout.hit(point, clips: clips) else { return }
            frozen = layout
            baseline = cue
            drag = KaraokeAxisDrag(hit: hit, cue: cue, linked: workspace.linked, snap: workspace.snap, scale: layout.scale)
            delta = KaraokeTimeMath.zero
            select(hit.clip, false)
        }, move: { translation in
            if let drag, let shift = drag.delta(for: translation) { delta = shift }
        }, end: { translation in
            if let drag, baseline == cue, workspace.primary == drag.hit.clip.id,
               let shift = drag.delta(for: translation), let command = drag.command(for: cue.id, delta: shift) {
                apply(command)
            }
            cancel()
        }, beginPan: {
            panOrigin = layout.origin - layout.minimum
        }, pan: { translation in
            if let panOrigin { workspace.viewport.scroll = min(layout.extent, max(0, panOrigin - translation / layout.scale)) }
        }, cancel: cancel, zoom: { factor, x in
            let current = self.layout(width: layout.width)
            workspace.viewport = current.zoomed(by: factor, at: x, viewport: workspace.viewport)
        })
        .accessibilityHidden(true)
    }

    private func reveal(_ clip: SubtitleKaraokeClip, in layout: KaraokeAxisLayout) {
        let left = layout.x(clip.start.seconds)
        let right = layout.x(clip.end.seconds)
        guard right < 12 || left > layout.width - 12 else { return }
        let middle = (clip.start.seconds + clip.end.seconds) / 2
        workspace.viewport.scroll = min(layout.extent, max(0, middle - layout.minimum - (layout.width / 2 - KaraokeAxisLayout.padding) / layout.scale))
    }

    private func cancel() {
        drag = nil
        baseline = nil
        frozen = nil
        panOrigin = nil
        delta = KaraokeTimeMath.zero
    }
}
