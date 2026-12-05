import SwiftUI

enum MobileShortcut: Int, CaseIterable, Identifiable {
    case newProject = 0, openProject, saveProject, saveProjectAs, openMedia
    case exportSubtitles = 6, undo, redo, settings, play, previousFrame, nextFrame
    case addSubtitle = 15, deleteSubtitle, splitSubtitle, mergeSubtitle, exportVideo
    case subtitleDetails = 32
    case copyClips = 39, pasteClips

    var id: Self { self }

    var title: LocalizedStringKey {
        switch self {
        case .newProject: "新建工程"
        case .openProject: "打开工程"
        case .saveProject: "保存工程"
        case .saveProjectAs: "另存为"
        case .openMedia: "打开媒体"
        case .exportSubtitles: "字幕导出"
        case .undo: "撤销"
        case .redo: "重做"
        case .settings: "设置"
        case .play: "播放／暂停"
        case .previousFrame: "上一帧"
        case .nextFrame: "下一帧"
        case .addSubtitle: "添加字幕"
        case .deleteSubtitle: "删除字幕"
        case .splitSubtitle: "在播放头拆分字幕"
        case .mergeSubtitle: "合并字幕"
        case .exportVideo: "视频压制"
        case .subtitleDetails: "字幕详情"
        case .copyClips: "复制片段"
        case .pasteClips: "粘贴片段"
        }
    }

    var defaultGesture: String {
        switch self {
        case .newProject: "CmdOrCtrl+N"
        case .openProject: "CmdOrCtrl+O"
        case .saveProject: "CmdOrCtrl+S"
        case .saveProjectAs: "CmdOrCtrl+Shift+S"
        case .openMedia: "CmdOrCtrl+Shift+O"
        case .exportSubtitles: "CmdOrCtrl+Shift+E"
        case .undo: "CmdOrCtrl+Z"
        case .redo: "CmdOrCtrl+Shift+Z"
        case .settings: "CmdOrCtrl+OemComma"
        case .play: "Space"
        case .previousFrame: "Left"
        case .nextFrame: "Right"
        case .addSubtitle: "CmdOrCtrl+Enter"
        case .deleteSubtitle: "Delete"
        case .splitSubtitle: "CmdOrCtrl+Shift+D"
        case .mergeSubtitle: "CmdOrCtrl+Shift+M"
        case .exportVideo: "CmdOrCtrl+E"
        case .subtitleDetails: ""
        case .copyClips: "CmdOrCtrl+C"
        case .pasteClips: "CmdOrCtrl+V"
        }
    }

    static func parse(_ gesture: String) -> (key: KeyEquivalent, modifiers: EventModifiers)? {
        let parts = gesture.trimmingCharacters(in: .whitespaces).split(separator: "+", omittingEmptySubsequences: false)
            .map { $0.trimmingCharacters(in: .whitespaces).lowercased() }
        guard let base = parts.last, !base.isEmpty else { return nil }
        let symbols: [String: Character] = ["oemcomma": ",", "oemperiod": ".", "oemplus": "+", "oemminus": "-",
                                             "oemquestion": "/", "oemsemicolon": ";", "oemopenbrackets": "[",
                                             "oemclosebrackets": "]", "oemquotes": "'", "oemtilde": "`"]
        let named: [String: KeyEquivalent] = ["enter": .return, "return": .return, "space": .space, "tab": .tab,
            "delete": .deleteForward, "back": .delete, "escape": .escape, "left": .leftArrow,
            "right": .rightArrow, "up": .upArrow, "down": .downArrow, "home": .home, "end": .end,
            "pageup": .pageUp, "pagedown": .pageDown]
        let key: KeyEquivalent
        if let namedKey = named[base] { key = namedKey }
        else if let symbol = symbols[base] { key = KeyEquivalent(symbol) }
        else if base.count == 1, let character = base.first, character.isASCII && character.isLetter { key = KeyEquivalent(character) }
        else if base.count == 2, base.first == "d", let character = base.last, character.isASCII && character.isNumber { key = KeyEquivalent(character) }
        else if base.first == "f", let index = Int(base.dropFirst()), (1...12).contains(index),
                let scalar = UnicodeScalar(0xF703 + index) { key = KeyEquivalent(Character(scalar)) }
        else { return nil }

        var modifiers: EventModifiers = []
        for part in parts.dropLast() {
            let modifier: EventModifiers
            switch part {
            case "cmdorctrl", "meta": modifier = .command
            case "control": modifier = .control
            case "alt": modifier = .option
            case "shift": modifier = .shift
            default: return nil
            }
            guard !modifiers.contains(modifier) else { return nil }
            modifiers.insert(modifier)
        }
        return (key, modifiers)
    }
}

extension MobileSettings {
    func shortcut(_ command: MobileShortcut) -> String {
        shortcutRows.first { $0["Command"]?.integer == command.rawValue }?["Gesture"]?.text ?? command.defaultGesture
    }

    func setShortcut(_ gesture: String, for command: MobileShortcut) throws {
        let value = gesture.trimmingCharacters(in: .whitespaces)
        if !value.isEmpty {
            guard value.count <= 128, !value.contains(where: { $0.isNewline }),
                  let target = MobileShortcut.parse(value) else {
                throw EngineError(message: "快捷键格式无效，请使用如 CmdOrCtrl+Shift+A、Space 或 F8 的格式。")
            }
            for row in shortcutRows where row["Command"]?.integer != command.rawValue {
                if let text = row["Gesture"]?.text, let existing = MobileShortcut.parse(text),
                   existing.key.character == target.key.character && existing.modifiers == target.modifiers {
                    throw EngineError(message: "该快捷键已分配给其他命令。")
                }
            }
        }
        let replacement = SettingsJSON.object(["Command": .number(Double(command.rawValue)), "Gesture": .string(value)])
        let current = shortcutRows
        guard current.contains(where: { $0["Command"]?.integer == command.rawValue }) else {
            throw EngineError(message: "设置包缺少对应的快捷键命令。")
        }
        set("ShortcutBindings", .array(current.map { $0["Command"]?.integer == command.rawValue ? replacement : $0 }))
    }

    private var shortcutRows: [SettingsJSON] {
        value("ShortcutBindings")?.elements ?? Self.defaultShortcutRows
    }

    private static let defaultShortcutRows: [SettingsJSON] = {
        guard let baseline = SettingsPackage.baseline else { return [] }
        return (try? SettingsPackage.inspect(baseline).preferences["ShortcutBindings"]?.elements) ?? []
    }()
}

extension View {
    @ViewBuilder
    func mobileShortcut(_ command: MobileShortcut, enabled: Bool = true) -> some View {
        if enabled, let binding = MobileShortcut.parse(MobileSettings.shared.shortcut(command)) {
            keyboardShortcut(binding.key, modifiers: binding.modifiers)
        } else {
            self
        }
    }
}
