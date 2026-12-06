import SwiftUI

enum MobileShortcut: Int, CaseIterable, Identifiable {
    case newProject = 0, openProject, saveProject, saveProjectAs, openMedia, importSubtitles
    case exportSubtitles = 6, undo, redo, settings, play, seekBackward, seekForward
    case addSubtitle = 15, deleteSubtitle, splitSubtitle, mergeSubtitle, exportVideo
    case subtitleDetails = 34
    case copyClips = 39, pasteClips
    case auditionBeforeSubtitle, auditionAfterSubtitle, auditionSubtitleBegin, auditionSubtitle
    case mergeProject = 48
    case seekClipStart = 49, seekClipEnd
    case auditionSubtitleEnd = 64, previousFrame, nextFrame

    var id: Self { self }

    var title: LocalizedStringResource {
        switch self {
        case .newProject: "新建工程"
        case .openProject: "打开工程"
        case .mergeProject: "合并工程"
        case .saveProject: "保存工程"
        case .saveProjectAs: "另存为"
        case .openMedia: "打开媒体"
        case .importSubtitles: "导入字幕"
        case .exportSubtitles: "字幕导出"
        case .undo: "撤销"
        case .redo: "重做"
        case .settings: "设置"
        case .play: "播放／暂停"
        case .seekBackward: "后退五秒"
        case .seekForward: "前进五秒"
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
        case .auditionBeforeSubtitle: "试听入点前"
        case .auditionAfterSubtitle: "试听出点后"
        case .auditionSubtitleBegin: "试听字幕开头"
        case .auditionSubtitle: "试听当前字幕"
        case .seekClipStart: "定位到片段起点"
        case .seekClipEnd: "定位到片段终点"
        case .auditionSubtitleEnd: "试听字幕结尾"
        }
    }

    var defaultGesture: String {
        switch self {
        case .newProject: "CmdOrCtrl+N"
        case .openProject: "CmdOrCtrl+O"
        case .mergeProject: ""
        case .saveProject: "CmdOrCtrl+S"
        case .saveProjectAs: "CmdOrCtrl+Shift+S"
        case .openMedia: "CmdOrCtrl+Shift+O"
        case .importSubtitles: "CmdOrCtrl+I"
        case .exportSubtitles: "CmdOrCtrl+Shift+E"
        case .undo: "CmdOrCtrl+Z"
        case .redo: "CmdOrCtrl+Shift+Z"
        case .settings: "CmdOrCtrl+OemComma"
        case .play: "Space"
        case .seekBackward, .seekForward: ""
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
        case .auditionBeforeSubtitle: "Q"
        case .auditionAfterSubtitle: "W"
        case .auditionSubtitleBegin: "E"
        case .auditionSubtitle: "R"
        case .seekClipStart: "Shift+Q"
        case .seekClipEnd: "Shift+W"
        case .auditionSubtitleEnd: ""
        }
    }

    var defaultCompatibilityGestures: [String] {
        switch self {
        case .undo: ["Control+Z"]
        case .redo: ["Control+Y", "Control+Shift+Z"]
        default: []
        }
    }

    var isSubtitlePanelAction: Bool {
        switch self {
        case .addSubtitle, .deleteSubtitle, .splitSubtitle, .mergeSubtitle, .subtitleDetails: true
        default: false
        }
    }

    static func parse(_ gesture: String) -> (key: KeyEquivalent, modifiers: EventModifiers)? {
        guard let binding = MobileShortcutGesture(gesture) else { return nil }
        return (binding.key, binding.modifiers)
    }
}

extension MobileSettings {
    func shortcut(_ command: MobileShortcut) -> String {
        shortcutRows.first { $0["Command"]?.integer == command.rawValue }?["Gesture"]?.text ?? command.defaultGesture
    }

    func setShortcut(_ gesture: String, for command: MobileShortcut) throws {
        let value = gesture.trimmingCharacters(in: .whitespaces)
        var normalized = ""
        if !value.isEmpty {
            guard let target = MobileShortcutGesture(value) else {
                throw EngineError(message: String(localized: "快捷键格式无效，请输入如 cmd+shift+A、Space 或 F8。", locale: locale))
            }
            normalized = target.serialized
            for row in shortcutRows where row["Command"]?.integer != command.rawValue {
                if let text = row["Gesture"]?.text, let existing = MobileShortcut.parse(text),
                   existing.key.character == target.key.character && existing.modifiers == target.modifiers {
                    throw EngineError(message: String(localized: "该快捷键已分配给其他命令。", locale: locale))
                }
            }
        }
        var rows = shortcutRows
        if let index = rows.firstIndex(where: { $0["Command"]?.integer == command.rawValue }) {
            rows[index] = rows[index].replacing(["Gesture"], with: .string(normalized))
        } else {
            rows.append(.object(["Command": .number(Double(command.rawValue)), "Gesture": .string(normalized)]))
        }
        set("ShortcutBindings", .array(rows))
    }

    func workbenchShortcutBindings(for commands: [MobileShortcut]) -> [MobileShortcut: [MobileShortcutKey]] {
        let configured = Dictionary(uniqueKeysWithValues: MobileShortcut.allCases.compactMap { command in
            MobileShortcutKey(shortcut(command)).map { (command, $0) }
        })
        return Dictionary(uniqueKeysWithValues: commands.compactMap { command in
            guard let primary = configured[command] else { return nil }
            var keys = [primary]
            if primary == MobileShortcutKey(command.defaultGesture) {
                keys += command.defaultCompatibilityGestures.compactMap(MobileShortcutKey.init)
                    .filter { !configured.values.contains($0) }
            }
            if command == .deleteSubtitle, let backspace = alternateClipBackspace {
                keys.append(backspace)
            }
            return (command, keys)
        })
    }

    var alternateClipBackspace: MobileShortcutKey? {
        guard MobileShortcutKey(shortcut(.deleteSubtitle)) == MobileShortcutKey("Delete"),
              let backspace = MobileShortcutKey("Back"),
              !MobileShortcut.allCases.contains(where: { MobileShortcutKey(shortcut($0)) == backspace }) else { return nil }
        return backspace
    }

    static let defaultShortcutRows: [SettingsJSON] = {
        if let baseline = SettingsPackage.baseline,
           let rows = try? SettingsPackage.inspect(baseline).preferences["ShortcutBindings"]?.elements {
            return rows
        }
        return MobileShortcut.allCases.map { .object(["Command": .number(Double($0.rawValue)), "Gesture": .string($0.defaultGesture)]) }
    }()
}
