import SwiftUI

struct TimelinePanel: View {
    let session: WorkbenchSession
    @State private var zoom = 1.0
    @State private var snap = true

    var body: some View {
        VStack(spacing: 0) {
            PanelHeader(title: "时间线", icon: "timeline.selection") {
                Button {
                    snap.toggle()
                } label: {
                    Label("吸附", systemImage: "move.3d")
                        .foregroundStyle(snap ? WorkbenchTheme.accent : .secondary)
                }
                .labelStyle(.iconOnly)
                .buttonStyle(.borderless)
                .accessibilityAddTraits(snap ? .isSelected : [])
                Button("缩小时间线", systemImage: "minus") { zoom = max(0.25, zoom / 1.4) }
                    .labelStyle(.iconOnly)
                Text("\(Int(zoom * 100))%").font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                Button("放大时间线", systemImage: "plus") { zoom = min(8, zoom * 1.4) }
                    .labelStyle(.iconOnly)
            }
            .buttonStyle(.borderless)
            ScrollView(.vertical) {
                timelineContent
            }
            Divider().overlay(WorkbenchTheme.separator)
            HStack {
                let tracks = session.snapshot?.tracks ?? []
                Text("\(tracks.count) 条轨道 · \(tracks.reduce(0) { $0 + $1.cues.count }) 个片段")
                Spacer()
                if let snapshot = session.snapshot {
                    Text("\(snapshot.width) × \(snapshot.height)")
                        .monospacedDigit()
                }
            }
            .font(.caption2)
            .foregroundStyle(.secondary)
            .padding(.horizontal, 9)
            .padding(.vertical, 6)
            .background(WorkbenchTheme.inset)
        }
        .accessibilityIdentifier("workbench.timeline")
    }

    private var timelineContent: some View {
        let tracks = session.snapshot?.tracks ?? []
        let rowHeight: CGFloat = 36
        let timelineHeight = 28 + 38 + rowHeight * CGFloat(max(tracks.count, 1))
        return GeometryReader { proxy in
            let labelWidth = min(110, max(62, proxy.size.width * 0.14))
            let widthPerSecond = max(27, (proxy.size.width - labelWidth) / 47) * zoom
            let totalWidth = max(proxy.size.width - labelWidth, widthPerSecond * session.timelineDuration)
            HStack(spacing: 0) {
                VStack(spacing: 0) {
                    label("轨道", color: .secondary, height: 28)
                    label("音频", color: .secondary, height: 38)
                    ForEach(Array(tracks.enumerated()), id: \.element.id) { index, track in
                        Button {
                            session.select(track: track)
                        } label: {
                            label(track.name, color: laneColor(index), height: rowHeight)
                                .background(track.id == session.track?.id ? laneColor(index).opacity(0.1) : .clear)
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(track.id == session.track?.id ? .isSelected : [])
                    }
                    if tracks.isEmpty {
                        label("字幕", color: .secondary, height: rowHeight)
                    }
                }
                .frame(width: labelWidth)
                .background(WorkbenchTheme.inset)
                .overlay(alignment: .trailing) {
                    Rectangle().fill(WorkbenchTheme.separator).frame(width: 1)
                }
                ScrollView(.horizontal, showsIndicators: true) {
                    ZStack(alignment: .topLeading) {
                        timelineGrid(width: totalWidth, pixelsPerSecond: widthPerSecond, height: timelineHeight)
                        VStack(spacing: 0) {
                            ruler(pixelsPerSecond: widthPerSecond)
                            timelineWaveform(width: totalWidth, pixelsPerSecond: widthPerSecond)
                                .frame(height: 38)
                            ForEach(Array(tracks.enumerated()), id: \.element.id) { index, track in
                                clips(track: track, index: index, pixelsPerSecond: widthPerSecond)
                                    .frame(height: rowHeight)
                            }
                            if tracks.isEmpty {
                                Rectangle().fill(.clear).frame(height: rowHeight)
                            }
                        }
                        Rectangle()
                            .fill(WorkbenchTheme.warning.opacity(0.92))
                            .frame(width: 1, height: timelineHeight)
                            .offset(x: max(0, session.projectTime) * widthPerSecond)
                            .allowsHitTesting(false)
                    }
                    .frame(width: totalWidth, height: timelineHeight)
                }
                .defaultScrollAnchor(.leading)
            }
        }
        .frame(height: timelineHeight)
    }

    private func label(_ value: String, color: Color, height: CGFloat) -> some View {
        HStack(spacing: 5) {
            Circle().fill(color).frame(width: 5, height: 5)
            Text(value).font(.caption).lineLimit(1)
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 6)
        .frame(height: height)
    }

    private func ruler(pixelsPerSecond: CGFloat) -> some View {
        let increment = pixelsPerSecond >= 62 ? 1.0 : pixelsPerSecond >= 32 ? 2.0 : pixelsPerSecond >= 16 ? 5.0 : 10.0
        return ZStack(alignment: .topLeading) {
            Rectangle().fill(WorkbenchTheme.inset.opacity(0.64))
            ForEach(0..<Int(session.timelineDuration / increment) + 1, id: \.self) { index in
                let time = Double(index) * increment
                Text(SessionDuration.format(time))
                    .font(.system(.caption2, design: .monospaced))
                    .foregroundStyle(.secondary)
                    .offset(x: time * pixelsPerSecond + 4, y: 6)
            }
        }
        .frame(height: 28)
        .contentShape(Rectangle())
        .gesture(
            SpatialTapGesture().onEnded { value in
                session.seek(snapTime(value.location.x / pixelsPerSecond))
            }
        )
        .accessibilityLabel("时间标尺")
        .accessibilityAdjustableAction { direction in
            switch direction {
            case .increment: session.seek(session.projectTime + increment)
            case .decrement: session.seek(session.projectTime - increment)
            @unknown default: break
            }
        }
    }

    private func timelineGrid(width: CGFloat, pixelsPerSecond: CGFloat, height: CGFloat) -> some View {
        Canvas { context, size in
            var grid = Path()
            let spacing = pixelsPerSecond * (pixelsPerSecond >= 32 ? 2 : pixelsPerSecond >= 16 ? 5 : 10)
            for position in stride(from: 0.0, through: width, by: spacing) {
                grid.move(to: CGPoint(x: position + 0.5, y: 0))
                grid.addLine(to: CGPoint(x: position + 0.5, y: height))
            }
            for position in [28.0, 66.0] {
                grid.move(to: CGPoint(x: 0, y: position))
                grid.addLine(to: CGPoint(x: size.width, y: position))
            }
            context.stroke(grid, with: .color(WorkbenchTheme.separator), lineWidth: 1)
        }
        .allowsHitTesting(false)
    }

    private func timelineWaveform(width: CGFloat, pixelsPerSecond: CGFloat) -> some View {
        let waveform = session.media.waveform
        let mediaWidth = session.media.duration * pixelsPerSecond
        return Canvas { context, size in
            guard !waveform.isEmpty, mediaWidth > 0 else { return }
            let step = mediaWidth / CGFloat(waveform.count)
            let reduction = max(Int(2 / max(step, 0.001)), 1)
            let middle = size.height / 2
            var peaks = Path()
            for index in stride(from: 0, to: waveform.count, by: reduction) {
                let value = waveform[index..<min(index + reduction, waveform.count)].max() ?? 0
                let amplitude = CGFloat(min(1, max(0, value))) * middle
                let x = CGFloat(index) * step - session.playbackOffset * pixelsPerSecond
                guard x >= 0, x <= width else { continue }
                peaks.move(to: CGPoint(x: x, y: middle - amplitude))
                peaks.addLine(to: CGPoint(x: x, y: middle + amplitude))
            }
            context.stroke(peaks, with: .color(WorkbenchTheme.accent.opacity(0.65)), lineWidth: 1)
        }
        .accessibilityLabel("媒体波形")
    }

    private func clips(track: SubtitleTrack, index: Int, pixelsPerSecond: CGFloat) -> some View {
        ZStack(alignment: .topLeading) {
            Color.clear
            ForEach(track.cues) { cue in
                let selected = cue.id == session.cueID
                Button {
                    session.select(cue: cue, track: track)
                } label: {
                    Text(cue.text.isEmpty ? "空字幕" : cue.text)
                        .font(.caption2)
                        .lineLimit(1)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 6)
                        .frame(height: 26)
                        .background(laneColor(index).opacity(selected ? 0.40 : 0.15), in: .rect(cornerRadius: 4))
                        .overlay(
                            RoundedRectangle(cornerRadius: 4)
                                .strokeBorder(laneColor(index).opacity(selected ? 1 : 0.35))
                        )
                }
                .buttonStyle(.plain)
                .accessibilityLabel(cue.text)
                .accessibilityAddTraits(selected ? .isSelected : [])
                .frame(width: max(10, (cue.end.seconds - cue.start.seconds) * pixelsPerSecond - 2))
                .offset(x: max(0, cue.start.seconds) * pixelsPerSecond, y: 4)
            }
        }
        .overlay(alignment: .bottom) { Rectangle().fill(WorkbenchTheme.separator).frame(height: 1) }
    }

    private func laneColor(_ index: Int) -> Color {
        index.isMultiple(of: 2) ? WorkbenchTheme.accent : WorkbenchTheme.secondaryTrack
    }

    private func snapTime(_ time: Double) -> Double {
        guard snap else { return time }
        let points = session.snapshot?.tracks.flatMap(\.cues).flatMap { [$0.start.seconds, $0.end.seconds] } ?? []
        guard let nearest = points.min(by: { abs($0 - time) < abs($1 - time) }), abs(nearest - time) < 0.16 else {
            return time
        }
        return nearest
    }
}
