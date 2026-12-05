import Foundation

final class ScopedFileAccess {
    private let url: URL
    private let opened: Bool

    init(_ url: URL) {
        self.url = url
        opened = url.startAccessingSecurityScopedResource()
    }

    deinit {
        if opened { url.stopAccessingSecurityScopedResource() }
    }
}
