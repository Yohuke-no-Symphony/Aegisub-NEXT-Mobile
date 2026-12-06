import Foundation
import ImageIO

struct AssetThumbnailRequest: Equatable, Sendable {
    let url: URL?
    let pixels: Int
    let refreshID: Int

    @concurrent func load() async -> CGImage? {
        guard let url, !Task.isCancelled else { return nil }
        var result: CGImage?
        NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: nil) { source in
            guard !Task.isCancelled,
                  let image = CGImageSourceCreateWithURL(source as CFURL, [kCGImageSourceShouldCache: false] as CFDictionary)
            else { return }
            let options: [CFString: Any] = [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceShouldCacheImmediately: true,
                kCGImageSourceThumbnailMaxPixelSize: pixels
            ]
            result = CGImageSourceCreateThumbnailAtIndex(image, 0, options as CFDictionary)
        }
        return result
    }
}
