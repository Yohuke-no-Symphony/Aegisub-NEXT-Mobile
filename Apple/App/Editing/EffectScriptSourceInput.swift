import SwiftUI
import UIKit

@MainActor
@Observable
final class EffectScriptSourceState {
    fileprivate(set) var completions: [MobileEffectScriptCompletion] = []
    fileprivate(set) var selected = 0
    fileprivate(set) var showsEmptyHint = false
    @ObservationIgnored fileprivate weak var coordinator: EffectScriptSourceInput.Coordinator?

    func requestCompletions() { coordinator?.requestCompletions() }
    func accept(_ completion: MobileEffectScriptCompletion) { coordinator?.accept(completion) }
    func reveal(_ diagnostic: EffectScriptDiagnostic) { coordinator?.reveal(diagnostic) }

    fileprivate func present(_ rows: [MobileEffectScriptCompletion], showEmpty: Bool = false) {
        showsEmptyHint = showEmpty && rows.isEmpty
        if rows != completions {
            completions = rows
            selected = 0
        }
    }

    fileprivate func moveSelection(_ direction: Int) {
        selected = max(0, min(completions.count - 1, selected + direction))
    }
}

struct EffectScriptSourceInput: UIViewRepresentable {
    @Binding var source: String
    let readOnly: Bool
    let state: EffectScriptSourceState
    @Environment(\.locale) private var locale
    @Environment(\.dynamicTypeSize) private var dynamicType

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeUIView(context: Context) -> ScriptCodeTextView {
        let view = ScriptCodeTextView()
        view.delegate = context.coordinator
        view.backgroundColor = UIColor(WorkbenchTheme.inset)
        view.adjustsFontForContentSizeCategory = true
        view.isEditable = !readOnly
        view.autocorrectionType = .no
        view.autocapitalizationType = .none
        view.spellCheckingType = .no
        view.smartDashesType = .no
        view.smartQuotesType = .no
        view.smartInsertDeleteType = .no
        view.accessibilityIdentifier = "library.source"
        view.accessibilityLabel = String(localized: "源码", locale: locale)
        let spacing = WorkbenchDesign.shared.metric("librarySpacing")
        view.textContainer.lineFragmentPadding = spacing / 2
        view.textContainerInset = UIEdgeInsets(top: spacing, left: spacing / 2, bottom: spacing, right: spacing / 2)
        view.font = Self.codeFont()
        view.text = source
        context.coordinator.attach(view)
        return view
    }

    func updateUIView(_ view: ScriptCodeTextView, context: Context) {
        context.coordinator.update(self, view: view, dynamicType: dynamicType)
    }

    static func dismantleUIView(_ view: ScriptCodeTextView, coordinator: Coordinator) {
        coordinator.detach(view)
    }

    fileprivate static func codeFont() -> UIFont {
        let size = UIFontMetrics(forTextStyle: .body).scaledValue(for: 14)
        return UIFont.monospacedSystemFont(ofSize: size, weight: .regular)
    }

    final class Coordinator: NSObject, UITextViewDelegate {
        private var parent: EffectScriptSourceInput
        private let engine = EffectScriptEditingSession()
        private weak var input: ScriptCodeTextView?
        private var analysis: Task<Void, Never>?
        private var highlightedSource: String?
        private var completedSource: String?
        private var tokens: [EffectScriptToken] = []
        private var applyingChange = false
        private var lastDynamicType: DynamicTypeSize?

        init(_ parent: EffectScriptSourceInput) { self.parent = parent }

        func attach(_ view: ScriptCodeTextView) {
            input = view
            parent.state.coordinator = self
            view.compositionEnded = { [weak self] in
                self?.didEdit()
            }
            view.hasCompletions = { [weak self] in self?.parent.state.completions.isEmpty == false }
            view.handleKey = { [weak self] input in
                self?.handleKey(input)
            }
            schedule(suggestions: false)
        }

        func detach(_ view: ScriptCodeTextView) {
            view.delegate = nil
            view.handleKey = nil
            view.compositionEnded = nil
            view.hasCompletions = nil
            if parent.state.coordinator === self { parent.state.coordinator = nil }
            analysis?.cancel()
        }

        func update(_ next: EffectScriptSourceInput, view: ScriptCodeTextView, dynamicType: DynamicTypeSize) {
            let languageChanged = next.locale.identifier != parent.locale.identifier
            parent = next
            view.isEditable = !next.readOnly
            view.accessibilityLabel = String(localized: "源码", locale: next.locale)
            if view.markedTextRange != nil { return }
            if !matchesSource(view.text, next.source) {
                applyingChange = true
                let position = min(view.selectedRange.location, next.source.utf16.count)
                view.text = next.source
                view.selectedRange = NSRange(location: position, length: 0)
                applyingChange = false
                schedule(suggestions: false)
            } else if languageChanged && !parent.state.completions.isEmpty {
                schedule(suggestions: true)
            }
            if dynamicType != lastDynamicType {
                lastDynamicType = dynamicType
                if matchesSource(highlightedSource, view.text) {
                    paint(view)
                } else {
                    view.font = EffectScriptSourceInput.codeFont()
                }
            }
        }

        func textViewDidChange(_ textView: UITextView) { didEdit() }

        func textViewDidChangeSelection(_ textView: UITextView) {
            guard !applyingChange else { return }
            if textView.markedTextRange != nil {
                hideCompletions()
                return
            }
            if !matchesSource(textView.text, parent.source) {
                didEdit()
            } else if !parent.state.completions.isEmpty {
                schedule(suggestions: textView.selectedRange.length == 0)
                if textView.selectedRange.length != 0 { hideCompletions() }
            }
        }

        func textViewDidEndEditing(_ textView: UITextView) {
            if !matchesSource(textView.text, parent.source) { didEdit() }
            hideCompletions()
        }

        func requestCompletions() {
            guard let input, input.isEditable, input.markedTextRange == nil else { return }
            if !input.isFirstResponder { input.becomeFirstResponder() }
            schedule(suggestions: true, immediately: true)
        }

        func accept(_ completion: MobileEffectScriptCompletion) {
            guard let input, input.isEditable, input.markedTextRange == nil,
                  matchesSource(completedSource, input.text), parent.state.completions.contains(completion),
                  input.selectedRange.length == 0,
                  completion.start >= 0, completion.length >= 0,
                  completion.start <= input.selectedRange.location,
                  input.selectedRange.location - completion.start == completion.length,
                  let start = input.position(from: input.beginningOfDocument, offset: completion.start),
                  let end = input.position(from: start, offset: completion.length),
                  let range = input.textRange(from: start, to: end) else { return }
            applyingChange = true
            input.replace(range, withText: completion.insertion)
            input.selectedRange = NSRange(location: completion.start + completion.insertion.utf16.count, length: 0)
            applyingChange = false
            parent.source = input.text
            hideCompletions()
            schedule(suggestions: false)
        }

        func reveal(_ diagnostic: EffectScriptDiagnostic) {
            guard let input, input.markedTextRange == nil, diagnostic.line > 0 else { return }
            let text = input.text as NSString
            var location = 0
            var line = 1
            while line < diagnostic.line, location < text.length {
                let range = text.lineRange(for: NSRange(location: location, length: 0))
                location = NSMaxRange(range)
                line += 1
            }
            var contentEnd = text.length
            if location < text.length {
                text.getLineStart(nil, end: nil, contentsEnd: &contentEnd, for: NSRange(location: location, length: 0))
            }
            let offset = min(max(0, diagnostic.column - 1), contentEnd - location)
            if input.isEditable { input.becomeFirstResponder() }
            input.selectedRange = NSRange(location: location + offset, length: 0)
            input.scrollRangeToVisible(input.selectedRange)
        }

        private func didEdit() {
            guard let input, !applyingChange else { return }
            if input.markedTextRange != nil {
                analysis?.cancel()
                hideCompletions()
                return
            }
            let changed = !matchesSource(input.text, parent.source)
            if changed { parent.source = input.text }
            if changed || !matchesSource(highlightedSource, input.text) {
                schedule(suggestions: input.isEditable && input.isFirstResponder)
            }
        }

        private func schedule(suggestions: Bool, immediately: Bool = false) {
            analysis?.cancel()
            guard let view = input, view.markedTextRange == nil else { return }
            let text = view.text ?? ""
            let wantsTokens = !matchesSource(highlightedSource, text)
            let caret: Int? = suggestions && view.isEditable && view.selectedRange.length == 0 ? view.selectedRange.location : nil
            if !wantsTokens && caret == nil { return }
            let language = parent.locale.language.languageCode?.identifier == "zh" ? "zh" : "en"
            analysis = Task { [weak self, weak view, engine] in
                do {
                    if !immediately { try await Task.sleep(for: .milliseconds(110)) }
                    let result = try await engine.analyze(text, caret: caret, includeTokens: wantsTokens, language: language)
                    try Task.checkCancellation()
                    guard let self, let view, self.input === view, view.markedTextRange == nil,
                          self.matchesSource(view.text, text) else { return }
                    if wantsTokens {
                        self.highlightedSource = text
                        self.tokens = result.tokens
                        self.paint(view)
                    }
                    if let caret, view.isFirstResponder, view.selectedRange == NSRange(location: caret, length: 0) {
                        self.completedSource = text
                        self.parent.state.present(result.completions, showEmpty: immediately)
                    }
                } catch {
                    if !Task.isCancelled { self?.hideCompletions() }
                }
            }
        }

        private func paint(_ input: ScriptCodeTextView) {
            guard input.markedTextRange == nil else { return }
            applyingChange = true
            defer { applyingChange = false }
            let base: [NSAttributedString.Key: Any] = [.font: EffectScriptSourceInput.codeFont(), .foregroundColor: UIColor.label]
            let selection = input.selectedRange
            let storage = input.textStorage
            storage.beginEditing()
            storage.setAttributes(base, range: NSRange(location: 0, length: storage.length))
            for token in tokens {
                guard token.start >= 0, token.length > 0, token.start <= storage.length,
                      token.length <= storage.length - token.start,
                      let color = color(for: token.kind) else { continue }
                storage.addAttribute(.foregroundColor, value: color,
                                     range: NSRange(location: token.start, length: token.length))
            }
            storage.endEditing()
            if input.selectedRange != selection { input.selectedRange = selection }
            input.typingAttributes = base
        }

        private func color(for kind: String) -> UIColor? {
            let key: String
            switch kind {
            case "keyword": key = "syntaxKeyword"
            case "property": key = "syntaxProperty"
            case "number": key = "syntaxNumber"
            case "string": key = "syntaxString"
            case "comment": key = "syntaxComment"
            case "function": key = "syntaxFunction"
            case "interpolation": key = "syntaxInterpolation"
            default: return nil
            }
            return UIColor(WorkbenchDesign.shared.color(key))
        }

        private func handleKey(_ key: String) {
            switch key {
            case " ": requestCompletions()
            case UIKeyCommand.inputEscape: hideCompletions()
            case UIKeyCommand.inputUpArrow: parent.state.moveSelection(-1)
            case UIKeyCommand.inputDownArrow: parent.state.moveSelection(1)
            default:
                let selection = parent.state.selected
                if parent.state.completions.indices.contains(selection) {
                    accept(parent.state.completions[selection])
                }
            }
        }

        private func hideCompletions() {
            completedSource = nil
            parent.state.present([])
        }

        private func matchesSource(_ a: String?, _ b: String?) -> Bool {
            guard let a, let b else { return a == nil && b == nil }
            return a.utf16.elementsEqual(b.utf16)
        }
    }
}

final class ScriptCodeTextView: UITextView {
    var compositionEnded: (() -> Void)?
    var hasCompletions: (() -> Bool)?
    var handleKey: ((String) -> Void)?
    private let lineNumbers = ScriptCodeLineNumbers()

    override init(frame: CGRect, textContainer: NSTextContainer?) {
        super.init(frame: frame, textContainer: textContainer)
        addSubview(lineNumbers)
        NotificationCenter.default.addObserver(self, selector: #selector(textStorageDidProcessEditing),
                                               name: NSTextStorage.didProcessEditingNotification, object: textStorage)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is unavailable") }

    override func layoutSubviews() {
        if let font {
            let width = lineNumbers.width(for: font)
            if textContainerInset.left != width { textContainerInset.left = width }
        }
        super.layoutSubviews()
        lineNumbers.frame = CGRect(origin: bounds.origin,
                                    size: CGSize(width: textContainerInset.left, height: bounds.height))
        lineNumbers.setNeedsDisplay()
    }

    override func unmarkText() {
        super.unmarkText()
        Task { @MainActor [weak self] in self?.compositionEnded?() }
    }

    override var keyCommands: [UIKeyCommand]? {
        guard isEditable, markedTextRange == nil else { return super.keyCommands }
        let showCompletions = UIKeyCommand(input: " ", modifierFlags: .control, action: #selector(acceptKey))
        showCompletions.wantsPriorityOverSystemBehavior = true
        var commands = [showCompletions]
        if hasCompletions?() == true {
            for input in [UIKeyCommand.inputUpArrow, UIKeyCommand.inputDownArrow, "\r", "\t", UIKeyCommand.inputEscape] {
                let command = UIKeyCommand(input: input, modifierFlags: [], action: #selector(acceptKey))
                command.wantsPriorityOverSystemBehavior = true
                commands.append(command)
            }
        }
        return commands + (super.keyCommands ?? [])
    }

    @objc private func acceptKey(_ command: UIKeyCommand) {
        guard let key = command.input, markedTextRange == nil else { return }
        handleKey?(key)
    }

    @objc private func textStorageDidProcessEditing() {
        if textStorage.editedMask.contains(.editedCharacters) { lineNumbers.updateLines(textStorage.string) }
        setNeedsLayout()
    }
}
