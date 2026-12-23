import UIKit

@MainActor
final class TextKitSelectionCoordinator: NSObject, UITextViewDelegate {
    var parent: TextKitSelectionEditor
    var isUpdating = false
    private var replacement: NSRange?
    private var composition: NSRange?

    init(_ parent: TextKitSelectionEditor) {
        self.parent = parent
    }

    func beginComposition(_ range: NSRange) {
        if composition == nil { composition = replacement ?? range }
    }

    func textView(_ textView: UITextView, shouldChangeTextIn range: NSRange, replacementText text: String) -> Bool {
        if !isUpdating, composition == nil, textView.markedTextRange == nil { replacement = range }
        return true
    }

    func textViewDidBeginEditing(_ textView: UITextView) {
        parent.onBegin?()
    }

    func textViewDidEndEditing(_ textView: UITextView) {
        guard !isUpdating else { return }
        publish(textView)
        parent.onEnd?()
    }

    func textViewDidChange(_ textView: UITextView) {
        publish(textView)
    }

    func textViewDidChangeSelection(_ textView: UITextView) {
        guard !isUpdating, textView.markedTextRange == nil, composition == nil,
              textView.text.utf16.elementsEqual(parent.value.utf16) else { return }
        parent.selection = textView.selectedRange
    }

    private func publish(_ textView: UITextView) {
        guard !isUpdating, textView.markedTextRange == nil else { return }
        let value = textView.text ?? ""
        let range = composition ?? replacement ?? parent.selection
        composition = nil
        replacement = nil
        if !value.utf16.elementsEqual(parent.value.utf16) {
            if let onEdit = parent.onEdit {
                guard onEdit(value, range, textView.selectedRange) else {
                    isUpdating = true
                    textView.text = parent.value
                    textView.selectedRange = parent.selection
                    isUpdating = false
                    return
                }
            } else {
                parent.value = value
            }
        }
        parent.selection = textView.selectedRange
    }
}
