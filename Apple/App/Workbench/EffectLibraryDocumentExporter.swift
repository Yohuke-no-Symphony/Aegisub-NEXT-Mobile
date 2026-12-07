import SwiftUI
import UIKit

struct EffectLibraryDocumentExporter: UIViewControllerRepresentable {
    let package: ExportedEffectLibrary
    let completed: (Bool) -> Void

    func makeUIViewController(context: Context) -> UIDocumentPickerViewController {
        let picker = UIDocumentPickerViewController(forExporting: [package.file], asCopy: true)
        picker.delegate = context.coordinator
        return picker
    }

    func updateUIViewController(_ controller: UIDocumentPickerViewController, context: Context) {}

    func makeCoordinator() -> Coordinator { Coordinator(package: package, completed: completed) }

    final class Coordinator: NSObject, UIDocumentPickerDelegate {
        private let package: ExportedEffectLibrary
        private let completed: (Bool) -> Void

        init(package: ExportedEffectLibrary, completed: @escaping (Bool) -> Void) {
            self.package = package
            self.completed = completed
        }

        func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) {
            completed(!urls.isEmpty)
        }

        func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) {
            completed(false)
        }
    }
}
