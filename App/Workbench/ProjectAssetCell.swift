import ImageIO
import SwiftUI

struct ProjectAssetCell: View {
    let entry: ProjectAssetBrowser.Entry
    let directory: URL?
    let refreshID: Int
    let icons: Bool
    let thumbnailSize: CGFloat
    @Environment(\.displayScale) private var scale
    @State private var thumbnail: CGImage?
    @State private var unavailable = false

    private var size: CGFloat { icons ? thumbnailSize : min(24, max(16, thumbnailSize / 4)) }
    private var request: AssetThumbnailRequest {
        .init(url: entry.image.url(in: directory), pixels: Int(ceil(size * scale)), refreshID: refreshID)
    }

    var body: some View {
        let layout = icons ? AnyLayout(VStackLayout(spacing: 2)) : AnyLayout(HStackLayout(spacing: 6))
        layout {
            Group {
                if let thumbnail {
                    Image(decorative: thumbnail, scale: scale).resizable().scaledToFit()
                } else {
                    Image(systemName: unavailable ? "exclamationmark.triangle" : "photo")
                        .foregroundStyle(unavailable ? WorkbenchTheme.warning : Color.secondary)
                }
            }
            .frame(width: size, height: size)
            .accessibilityHidden(true)
            Text(verbatim: entry.name).lineLimit(1).truncationMode(.middle)
                .frame(maxWidth: .infinity, alignment: icons ? .center : .leading)
            if unavailable {
                let status: LocalizedStringKey = entry.image.linked ? "需要重新授权" : "素材文件不可用"
                if icons { Text(status).font(.caption2).foregroundStyle(WorkbenchTheme.warning) }
                else { Image(systemName: "exclamationmark.circle").foregroundStyle(WorkbenchTheme.warning).accessibilityLabel(status) }
            } else if entry.image.linked {
                Image(systemName: "link").font(.caption2).foregroundStyle(.secondary).accessibilityLabel("链接原文件")
            }
            if !icons { Text("使用 \(entry.image.uses) 次").font(.caption2).foregroundStyle(.secondary) }
        }
        .font(.footnote)
        .frame(maxWidth: .infinity, minHeight: icons ? nil : 34)
        .contentShape(Rectangle())
        .accessibilityElement(children: .combine)
        .task(id: request) {
            let source = request
            thumbnail = nil
            unavailable = false
            let result = await source.load()
            guard !Task.isCancelled else { return }
            thumbnail = result
            unavailable = result == nil
        }
    }
}
