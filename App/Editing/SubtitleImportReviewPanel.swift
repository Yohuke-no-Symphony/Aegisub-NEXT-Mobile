import SwiftUI

struct SubtitleImportReviewPanel: View {
    let session: WorkbenchSession
    let review: SubtitleImportReview
    @Environment(\.dismiss) private var dismiss
    @State private var isImporting = false
    @State private var failure: String?

    var body: some View {
        NavigationStack {
            List {
                Section {
                    LabeledContent("来源", value: review.fileName)
                    LabeledContent("字幕", value: review.details.subtitleCount.formatted())
                    LabeledContent("图形", value: review.details.graphicCount.formatted())
                }
                Section("新轨道") {
                    ForEach(Array(review.details.tracks.enumerated()), id: \.offset) { _, name in
                        Text(name)
                    }
                }
                if !review.details.samples.isEmpty {
                    Section("字幕预览") {
                        ForEach(review.details.samples) { sample in
                            VStack(alignment: .leading, spacing: 4) {
                                Text("\(sample.start.display) – \(sample.end.display)")
                                    .font(.caption.monospacedDigit())
                                    .foregroundStyle(.secondary)
                                Text(sample.text)
                            }
                        }
                    }
                }
                if !review.details.diagnostics.isEmpty {
                    Section("转换诊断") {
                        ForEach(Array(review.details.diagnostics.enumerated()), id: \.offset) { _, diagnostic in
                            Label(diagnostic.message, systemImage: "exclamationmark.triangle")
                        }
                    }
                }
                if let failure { Text(failure).foregroundStyle(.red) }
            }
            .navigationTitle("确认导入字幕")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }.disabled(isImporting)
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("导入", action: commit)
                        .disabled(isImporting)
                        .accessibilityIdentifier("subtitle-import.commit")
                }
            }
        }
        .interactiveDismissDisabled(isImporting)
        .accessibilityIdentifier("subtitle-import.review")
    }

    private func commit() {
        isImporting = true
        failure = nil
        Task {
            defer { isImporting = false }
            do {
                try await session.commitSubtitleImport(review)
                dismiss()
            } catch {
                failure = error.localizedDescription
            }
        }
    }
}
