import UIKit

final class ScriptCodeLineNumbers: UIView {
    private var lineStarts = [0]
    private let padding = WorkbenchDesign.shared.metric("librarySpacing") / 2

    init() {
        super.init(frame: .zero)
        isUserInteractionEnabled = false
        accessibilityElementsHidden = true
        isOpaque = false
        contentMode = .redraw
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is unavailable") }

    func updateLines(_ source: String) {
        let text = source as NSString
        var starts = [0]
        var location = 0
        while location < text.length {
            var lineEnd = 0
            var contentsEnd = 0
            text.getLineStart(nil, end: &lineEnd, contentsEnd: &contentsEnd, for: NSRange(location: location, length: 0))
            if contentsEnd < lineEnd { starts.append(lineEnd) }
            location = lineEnd
        }
        lineStarts = starts
    }

    func width(for font: UIFont) -> CGFloat {
        let sample = String(repeating: "0", count: max(2, String(lineStarts.count).count)) as NSString
        return ceil(sample.size(withAttributes: [.font: font]).width + 2 * padding)
    }

    override func draw(_ rect: CGRect) {
        guard let input = superview as? UITextView, let font = input.font,
              let context = UIGraphicsGetCurrentContext() else { return }
        input.backgroundColor?.setFill()
        context.fill(rect)
        let pixel = 1 / traitCollection.displayScale
        UIColor.tertiaryLabel.setFill()
        context.fill(CGRect(x: bounds.maxX - pixel, y: bounds.minY, width: pixel, height: bounds.height))

        let firstVisible = CGPoint(x: frame.maxX + input.textContainer.lineFragmentPadding, y: frame.minY)
        let start = input.beginningOfDocument
        let offset = input.closestPosition(to: firstVisible).map { input.offset(from: start, to: $0) } ?? 0
        let attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: UIColor.secondaryLabel]
        for index in max(0, lineIndex(at: offset) - 1)..<lineStarts.count {
            guard let position = input.position(from: start, offset: lineStarts[index]) else { break }
            let caret = input.caretRect(for: position)
            if caret.minY >= frame.maxY { break }
            if caret.maxY <= frame.minY { continue }

            let label = String(index + 1) as NSString
            let size = label.size(withAttributes: attributes)
            label.draw(at: CGPoint(x: bounds.maxX - padding - size.width, y: caret.midY - frame.minY - size.height / 2),
                       withAttributes: attributes)
        }
    }

    private func lineIndex(at offset: Int) -> Int {
        var lower = 0
        var upper = lineStarts.count
        while lower + 1 < upper {
            let middle = lower + (upper - lower) / 2
            if lineStarts[middle] <= offset {
                lower = middle
            } else {
                upper = middle
            }
        }
        return lower
    }
}
