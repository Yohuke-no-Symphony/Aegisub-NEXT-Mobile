import SwiftUI

struct ResourceLibraryStylePreview: View {
    let directory: URL
    let presetID: String?
    let style: SubtitleAppearance
    let width: CGFloat
    @Environment(\.locale) private var locale
    @State private var session = LibraryStylePreviewSession()
    @State private var frame: CGImage?
    @State private var problem: String?
    private let design = WorkbenchDesign.shared

    var body: some View {
        let request = LibraryStylePreviewRequest(directory: directory.path, presetId: presetID,
                                                 style: style, text: String(localized: "示例字幕", locale: locale))
        VStack(spacing: 4) {
            design.color("subtitlePreviewCanvas")
                .overlay {
                    if let frame {
                        Image(decorative: frame, scale: 1).resizable().scaledToFit()
                    }
                }
                .frame(width: width, height: width * 9 / 16)
                .clipShape(.rect(cornerRadius: design.metric("libraryRadius")))
                .accessibilityElement(children: .ignore)
                .accessibilityLabel("样式预览")
                .accessibilityIdentifier("library.style.preview")
            if let problem {
                Text(verbatim: EffectLibraryText.localized(problem))
                    .font(.caption)
                    .foregroundStyle(WorkbenchTheme.warning)
                    .lineLimit(2)
            }
        }
        .frame(maxWidth: .infinity)
        .padding(.horizontal, design.metric("librarySpacing"))
        .task(id: request) {
            do {
                try await Task.sleep(for: .milliseconds(100))
                let image = try await session.render(request)
                try Task.checkCancellation()
                frame = image
                problem = nil
            } catch {
                guard !Task.isCancelled else { return }
                problem = error.localizedDescription
            }
        }
    }
}
