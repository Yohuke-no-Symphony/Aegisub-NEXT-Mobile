import Foundation

struct ProjectFileReplacement {
    let destination: URL
    var error: Error?

    mutating func write(_ bytes: UnsafePointer<UInt8>, count: Int) -> Int32 {
        do {
            let files = FileManager.default
            let attributes = try files.attributesOfItem(atPath: destination.path)
            guard attributes[.type] as? FileAttributeType == .typeRegular else {
                throw CocoaError(.fileWriteInvalidFileName)
            }
            let directory = try files.url(for: .itemReplacementDirectory, in: .userDomainMask,
                                          appropriateFor: destination, create: true)
            defer { try? files.removeItem(at: directory) }
            let staged = directory.appending(path: destination.lastPathComponent, directoryHint: .notDirectory)
            let contents = Data(bytesNoCopy: UnsafeMutableRawPointer(mutating: bytes), count: count, deallocator: .none)
            try contents.write(to: staged, options: .withoutOverwriting)
            let handle = try FileHandle(forWritingTo: staged)
            defer { try? handle.close() }
            try handle.synchronize()
            _ = try files.replaceItemAt(destination, withItemAt: staged)
            return 0
        } catch {
            self.error = error
            return 1
        }
    }
}
