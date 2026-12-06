import SwiftUI
import UniformTypeIdentifiers

struct TaskCenterView: View {
    @Environment(\.dismiss) private var dismiss
    var center = MobileTaskCenter.shared
    @State private var choosingMedia = false
    @State private var selectedJob: UUID?
    @State private var inspectingJob: UUID?
    @State private var authorizationError: String?

    var body: some View {
        NavigationStack {
            Group {
                if center.entries.isEmpty {
                    ContentUnavailableView("暂无任务", systemImage: "tray")
                } else {
                    List(center.entries) { entry in
                        VStack(alignment: .leading, spacing: 8) {
                            HStack(alignment: .top) {
                                Label(entry.kind.title, systemImage: entry.kind.icon).font(.headline)
                                Spacer(minLength: 8)
                                Text(entry.state.title)
                                    .font(.caption.weight(.semibold))
                                    .multilineTextAlignment(.trailing)
                                    .padding(.horizontal, 8)
                                    .padding(.vertical, 3)
                                    .background(entry.state.badgeColor.opacity(0.25), in: Capsule())
                            }
                            HStack(alignment: .firstTextBaseline) {
                                Text(entry.title).lineLimit(1)
                                Spacer(minLength: 8)
                                Text(entry.started, style: .time)
                                    .font(.footnote).foregroundStyle(.secondary)
                                    .fixedSize()
                            }
                            if entry.state == .preparing || inspectingJob == entry.id {
                                ProgressView()
                            } else if entry.state.isActive {
                                ProgressView(value: entry.progress)
                            }
                            if let detail = entry.detail {
                                Text(detail).font(.footnote).foregroundStyle(WorkbenchTheme.warning)
                            }
                            if !entry.state.isActive {
                                HStack {
                                    if let url = center.output(for: entry.id) {
                                        ShareLink(item: url) { Label("存储或分享", systemImage: "square.and.arrow.up") }
                                    }
                                    if center.canRetry(entry.id) { Button("重试") { center.retry(entry.id) } }
                                    if center.canAuthorize(entry.id) {
                                        Button("重新选择原素材") {
                                            selectedJob = entry.id
                                            choosingMedia = true
                                        }.disabled(inspectingJob != nil)
                                    }
                                }
                                .buttonStyle(.borderless)
                                .font(.footnote)
                            }
                        }
                        .padding(.vertical, 4)
                        .swipeActions(edge: .trailing, allowsFullSwipe: false) {
                            if entry.state.isActive {
                                Button("取消", systemImage: "xmark.circle") { center.cancel(entry.id) }
                                    .tint(.orange)
                                    .disabled(entry.state == .cancelling)
                            } else {
                                Button("删除", systemImage: "trash", role: .destructive) { center.remove(entry.id) }
                            }
                        }
                    }
                }
            }
            .navigationTitle("任务中心")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("关闭") { dismiss() }.accessibilityIdentifier("tasks.close")
                }
            }
        }
        .accessibilityIdentifier("tasks.sheet")
        .fileImporter(isPresented: $choosingMedia, allowedContentTypes: [.movie, .video, .audiovisualContent]) { result in
            guard let job = selectedJob else { return }
            selectedJob = nil
            inspectingJob = job
            Task {
                defer { inspectingJob = nil }
                do {
                    try await center.authorizeMedia(job, url: result.get())
                } catch {
                    authorizationError = error.localizedDescription
                }
            }
        }
        .alert("无法恢复压制", isPresented: Binding(get: { authorizationError != nil }, set: { if !$0 { authorizationError = nil } })) {
            Button("好", role: .cancel) { authorizationError = nil }
        } message: {
            Text(authorizationError ?? "")
        }
    }
}

private extension MobileTask.State {
    var badgeColor: Color {
        switch self {
        case .preparing: .cyan
        case .queued: .indigo
        case .running: .blue
        case .cancelling: .orange
        case .completed: .green
        case .failed: .red
        case .cancelled: .gray
        case .interrupted: .brown
        case .needsMedia: .purple
        }
    }
}
