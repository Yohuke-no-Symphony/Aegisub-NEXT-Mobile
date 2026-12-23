import SwiftUI
import UIKit

struct TextKitSelectionEditor: UIViewRepresentable {
    static let inlineTextInsets = UIEdgeInsets(top: 4, left: 6, bottom: 4, right: 6)

    @Binding var value: String
    @Binding var selection: NSRange
    var spans: [InlineSubtitleStyle] = []
    var karaokeDefaults: [InlineSubtitleStyle] = []
    var karaokeSpans: [InlineSubtitleStyle] = []
    var baseStyle: SubtitleAppearance? = nil
    var fontScale = 1.0
    var isInline = false
    var accessibilityID = "subtitles.rich.text"
    var onBegin: (() -> Void)? = nil
    var onEnd: (() -> Void)? = nil
    var onAdvance: (() -> Void)? = nil
    var requestFocus = false
    var editable = true
    var highlightSelection = false
    var typingStyle: SubtitleAppearance?
    var onEdit: ((String, NSRange, NSRange) -> Bool)?

    func makeUIView(context: Context) -> SubtitleTextView {
        let view = SubtitleTextView(usingTextLayoutManager: true)
        view.delegate = context.coordinator
        view.backgroundColor = UIColor(WorkbenchTheme.inset)
        if isInline {
            view.textContainerInset = Self.inlineTextInsets
            view.textContainer.lineFragmentPadding = 0
        } else {
            view.textContainerInset = UIEdgeInsets(top: 7, left: 5, bottom: 7, right: 5)
        }
        view.layer.cornerRadius = 7
        view.adjustsFontForContentSizeCategory = true
        view.alwaysBounceVertical = false
        return view
    }

    func updateUIView(_ view: SubtitleTextView, context: Context) {
        let coordinator = context.coordinator
        coordinator.parent = self
        view.accessibilityIdentifier = accessibilityID
        view.accessibilityLabel = "字幕内容"
        view.isEditable = editable
        let accent = UIColor(WorkbenchTheme.accent)
        view.tintColor = accent
        view.onAdvance = onAdvance
        view.requestsEditingFocus = requestFocus
        guard view.markedTextRange == nil else { return }

        let traits = view.traitCollection.modifyingTraits {
            $0.userInterfaceStyle = UIUserInterfaceStyle(context.environment.colorScheme)
            $0.preferredContentSizeCategory = UIContentSizeCategory(context.environment.dynamicTypeSize)
        }
        let attributed = styledText(for: traits)
        let newSelection = validSelection
        if highlightSelection, newSelection.length > 0 {
            attributed.addAttribute(.backgroundColor, value: accent.withAlphaComponent(0.28), range: newSelection)
        }
        coordinator.isUpdating = true
        defer { coordinator.isUpdating = false }
        if view.attributedText != attributed {
            if (view.text ?? "").utf16.elementsEqual(value.utf16) {
                view.textStorage.setAttributedString(attributed)
            } else {
                view.attributedText = attributed
            }
        }
        if view.selectedRange != newSelection {
            view.selectedRange = newSelection
        }
        if let typingStyle, newSelection.length == 0 {
            view.typingAttributes = attributes(for: typingStyle, traits: traits)
        } else if attributed.length > 0 {
            var typing = attributed.attributes(at: max(0, min(attributed.length - 1, newSelection.location)), effectiveRange: nil)
            typing.removeValue(forKey: .backgroundColor)
            view.typingAttributes = typing
        } else {
            view.typingAttributes = attributes(for: baseStyle ?? SubtitleAppearance(), traits: traits)
        }
    }

    func makeCoordinator() -> TextKitSelectionCoordinator {
        TextKitSelectionCoordinator(self)
    }

    private var validSelection: NSRange {
        Range(selection, in: value) != nil ? selection : NSRange(location: value.utf16.count, length: 0)
    }

    private func styledText(for traits: UITraitCollection) -> NSMutableAttributedString {
        let base = baseStyle ?? SubtitleAppearance()
        let result = NSMutableAttributedString(string: value, attributes: attributes(for: base, traits: traits))
        let regular = spans.filter { Range(NSRange(location: $0.startIndex, length: $0.length), in: value) != nil }
        let defaults = karaokeDefaults.filter { Range(NSRange(location: $0.startIndex, length: $0.length), in: value) != nil }
        let karaoke = karaokeSpans.filter { Range(NSRange(location: $0.startIndex, length: $0.length), in: value) != nil }
        var boundaries = Set([0, value.utf16.count])
        for span in regular + defaults + karaoke {
            boundaries.insert(span.startIndex)
            boundaries.insert(span.startIndex + span.length)
        }
        let sorted = boundaries.sorted()
        var regularIndex = 0
        var defaultsIndex = 0
        var karaokeIndex = 0
        for (start, end) in zip(sorted, sorted.dropFirst()) {
            while regularIndex < regular.count, regular[regularIndex].startIndex + regular[regularIndex].length <= start {
                regularIndex += 1
            }
            while karaokeIndex < karaoke.count, karaoke[karaokeIndex].startIndex + karaoke[karaokeIndex].length <= start {
                karaokeIndex += 1
            }
            while defaultsIndex < defaults.count, defaults[defaultsIndex].startIndex + defaults[defaultsIndex].length <= start {
                defaultsIndex += 1
            }
            var style = base
            if regularIndex < regular.count, regular[regularIndex].startIndex <= start {
                style = style.overlaying(regular[regularIndex].style)
            }
            if defaultsIndex < defaults.count, defaults[defaultsIndex].startIndex <= start {
                style = style.overlaying(defaults[defaultsIndex].style)
            }
            if karaokeIndex < karaoke.count, karaoke[karaokeIndex].startIndex <= start {
                style = style.overlaying(karaoke[karaokeIndex].style)
            }
            result.setAttributes(attributes(for: style, traits: traits), range: NSRange(location: start, length: end - start))
        }
        return result
    }

    private func attributes(for style: SubtitleAppearance, traits: UITraitCollection) -> [NSAttributedString.Key: Any] {
        let textStyle: UIFont.TextStyle = isInline ? .subheadline : .body
        let defaultFont = UIFont.preferredFont(forTextStyle: textStyle, compatibleWith: traits)
        let size = style.fontSize.map {
            let scaledSize = UIFontMetrics(forTextStyle: textStyle).scaledValue(for: $0 * fontScale, compatibleWith: traits)
            return min(defaultFont.pointSize * 2, max(defaultFont.pointSize, scaledSize))
        } ?? defaultFont.pointSize
        let font = style.fontFamily.flatMap { UIFont(name: $0, size: size) }
            ?? style.fontFamily.flatMap { family in
                UIFont.fontNames(forFamilyName: family).first.flatMap { UIFont(name: $0, size: size) }
            }
            ?? defaultFont.withSize(size)
        var descriptorTraits = font.fontDescriptor.symbolicTraits
        if let bold = style.bold {
            if bold { descriptorTraits.insert(.traitBold) } else { descriptorTraits.remove(.traitBold) }
        }
        if let italic = style.italic {
            if italic { descriptorTraits.insert(.traitItalic) } else { descriptorTraits.remove(.traitItalic) }
        }
        let descriptor = font.fontDescriptor.withSymbolicTraits(descriptorTraits) ?? font.fontDescriptor
        var result: [NSAttributedString.Key: Any] = [
            .font: UIFont(descriptor: descriptor, size: size),
            .foregroundColor: editingColor(style.colorHex, traits: traits)
        ]
        if style.underline == true { result[.underlineStyle] = NSUnderlineStyle.single.rawValue }
        if style.strikethrough == true { result[.strikethroughStyle] = NSUnderlineStyle.single.rawValue }
        if let spacing = style.letterSpacing {
            result[.kern] = min(size / 4, max(-size / 20, spacing * fontScale))
        }
        return result
    }

    private func editingColor(_ hex: String?, traits: UITraitCollection) -> UIColor {
        guard let hex else { return .label }
        let fill = UIColor(StyleColor.color(hex)).resolvedColor(with: traits)
        let background = UIColor(WorkbenchTheme.inset).resolvedColor(with: traits)
        var r = CGFloat.zero, g = CGFloat.zero, b = CGFloat.zero, alpha = CGFloat.zero
        var br = CGFloat.zero, bg = CGFloat.zero, bb = CGFloat.zero
        guard fill.getRed(&r, green: &g, blue: &b, alpha: &alpha),
              background.getRed(&br, green: &bg, blue: &bb, alpha: nil) else { return .label }

        func luminance(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat) -> CGFloat {
            func linear(_ value: CGFloat) -> CGFloat {
                value <= 0.04045 ? value / 12.92 : pow((value + 0.055) / 1.055, 2.4)
            }
            return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b)
        }
        let ink = luminance(br + (r - br) * alpha, bg + (g - bg) * alpha, bb + (b - bb) * alpha)
        let paper = luminance(br, bg, bb)
        return (max(ink, paper) + 0.05) / (min(ink, paper) + 0.05) >= 4.5 ? fill : .label
    }
}

extension SubtitleAppearance {
    func overlaying(_ style: SubtitleAppearance) -> SubtitleAppearance {
        SubtitleAppearance(
            fontFamily: style.fontFamily ?? fontFamily, fontSize: style.fontSize ?? fontSize,
            bold: style.bold ?? bold, italic: style.italic ?? italic, underline: style.underline ?? underline,
            outlineWidth: style.outlineWidth ?? outlineWidth, colorHex: style.colorHex ?? colorHex,
            outlineColorHex: style.outlineColorHex ?? outlineColorHex, position: position,
            strikethrough: style.strikethrough ?? strikethrough, letterSpacing: style.letterSpacing ?? letterSpacing,
            fillBlur: style.fillBlur ?? fillBlur, outlineBlur: style.outlineBlur ?? outlineBlur,
            shadowX: style.shadowX ?? shadowX, shadowY: style.shadowY ?? shadowY,
            shadowBlur: style.shadowBlur ?? shadowBlur, shadowColorHex: style.shadowColorHex ?? shadowColorHex
        )
    }
}
