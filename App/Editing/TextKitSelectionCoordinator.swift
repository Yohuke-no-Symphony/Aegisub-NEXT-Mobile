import UIKit

@MainActor
final class TextKitSelectionCoordinator: NSObject, UITextViewDelegate {
    var parent: TextKitSelectionEditor
    var isUpdating = false

    init(_ parent: TextKitSelectionEditor) {
        self.parent = parent
    }

    func textViewDidBeginEditing(_ textView: UITextView) {
        parent.onBegin?()
    }

    func textViewDidEndEditing(_ textView: UITextView) {
        guard !isUpdating else { return }
        if let text = textView.text, !text.utf16.elementsEqual(parent.value.utf16) { parent.value = text }
        parent.onEnd?()
    }

    func textViewDidChange(_ textView: UITextView) {
        guard !isUpdating, textView.markedTextRange == nil else { return }
        parent.value = textView.text
        parent.selection = textView.selectedRange
    }

    func textViewDidChangeSelection(_ textView: UITextView) {
        guard !isUpdating, textView.markedTextRange == nil else { return }
        if let text = textView.text, !text.utf16.elementsEqual(parent.value.utf16) { parent.value = text }
        parent.selection = textView.selectedRange
    }
}
