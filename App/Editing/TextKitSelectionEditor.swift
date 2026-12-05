import SwiftUI
import UIKit

struct TextKitSelectionEditor: UIViewRepresentable {
    @Binding var value: String
    @Binding var selection: NSRange
    var spans: [InlineSubtitleStyle]

    func makeUIView(context: Context) -> UITextView {
        let text = UITextView(usingTextLayoutManager: true)
        text.delegate = context.coordinator
        text.backgroundColor = UIColor(WorkbenchTheme.inset)
        text.textContainerInset = UIEdgeInsets(top: 9, left: 7, bottom: 9, right: 7)
        text.layer.cornerRadius = 7
        text.adjustsFontForContentSizeCategory = true
        text.accessibilityIdentifier = "subtitles.rich.text"
        return text
    }

    func updateUIView(_ view: UITextView, context: Context) {
        context.coordinator.parent = self
        let attributed = NSMutableAttributedString(string: value, attributes: [
            .font: UIFont.preferredFont(forTextStyle: .body),
            .foregroundColor: UIColor.label
        ])
        for span in spans {
            let range = NSRange(location: span.startIndex, length: span.length)
            guard Range(range, in: value) != nil else { continue }
            let style = span.style
            if let hex = style.colorHex {
                attributed.addAttribute(.foregroundColor, value: UIColor(StyleColor.color(hex)), range: range)
            }
            if style.bold != nil || style.italic != nil {
                var traits = UIFontDescriptor.SymbolicTraits()
                if style.bold == true { traits.insert(.traitBold) }
                if style.italic == true { traits.insert(.traitItalic) }
                let descriptor = UIFont.preferredFont(forTextStyle: .body).fontDescriptor
                if let current = descriptor.withSymbolicTraits(traits) {
                    attributed.addAttribute(.font, value: UIFont(descriptor: current, size: 0), range: range)
                }
            }
            if style.underline == true {
                attributed.addAttribute(.underlineStyle, value: NSUnderlineStyle.single.rawValue, range: range)
            }
        }
        guard view.attributedText != attributed, view.markedTextRange == nil else { return }
        let existing = selection
        context.coordinator.isUpdating = true
        view.attributedText = attributed
        if Range(existing, in: value) != nil {
            view.selectedRange = existing
        }
        context.coordinator.isUpdating = false
    }

    func makeCoordinator() -> TextKitSelectionCoordinator {
        TextKitSelectionCoordinator(self)
    }
}
