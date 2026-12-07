import Foundation

struct EffectScriptDraft: Identifiable {
    enum Mode {
        case new
        case edit(String)
        case readOnly
    }

    let id = UUID()
    let mode: Mode
    var title: String
    var source: String

    init(title: String = "", source: String = "", mode: Mode = .new) {
        self.title = title
        self.source = source
        self.mode = mode
    }

    init(preset: SubtitleEffectPreset) {
        self.init(title: preset.name, source: preset.source,
                  mode: preset.id.hasPrefix("builtin:") || preset.id.hasPrefix("project:") ? .readOnly : .edit(preset.id))
    }

    var presetID: String? {
        if case .edit(let id) = mode { return id }
        return nil
    }

    var isReadOnly: Bool {
        if case .readOnly = mode { return true }
        return false
    }
}
