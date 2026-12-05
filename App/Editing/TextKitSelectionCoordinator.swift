import UIKit

@MainActor
final class TextKitSelectionCoordinator: NSObject, UITextViewDelegate {
    var parent: TextKitSelectionEditor
    var isUpdating = false

    init(_ parent: TextKitSelectionEditor) {
        self.parent = parent
    }

    func textViewDidChange(_ textView: UITextView) {
        guard !isUpdating, textView.markedTextRange == nil else { return }
        parent.value = textView.text
        parent.selection = textView.selectedRange
    }

    func textViewDidChangeSelection(_ textView: UITextView) {
        guard !isUpdating, textView.markedTextRange == nil else { return }
        parent.selection = textView.selectedRange
    }
}
