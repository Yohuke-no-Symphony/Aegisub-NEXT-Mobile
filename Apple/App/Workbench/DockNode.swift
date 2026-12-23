import Foundation

indirect enum DockNode: Codable, Equatable, Identifiable {
    case split(id: UUID, axis: DockAxis, ratio: Double, first: DockNode, second: DockNode)
    case tabs(id: UUID, panels: [WorkbenchPanel], active: WorkbenchPanel)

    var id: UUID {
        switch self {
        case .split(let id, _, _, _, _), .tabs(let id, _, _): id
        }
    }

    var panels: [WorkbenchPanel] {
        switch self {
        case .split(_, _, _, let first, let second): first.panels + second.panels
        case .tabs(_, let panels, _): panels
        }
    }

    var groups: [UUID] {
        switch self {
        case .split(_, _, _, let first, let second): first.groups + second.groups
        case .tabs(let id, _, _): [id]
        }
    }

    var labelPanel: WorkbenchPanel {
        switch self {
        case .split(_, _, _, let first, _): first.labelPanel
        case .tabs(_, _, let active): active
        }
    }

    func group(_ id: UUID) -> DockNode? {
        switch self {
        case .split(_, _, _, let first, let second):
            first.group(id) ?? second.group(id)
        case .tabs(let nodeID, _, _):
            nodeID == id ? self : nil
        }
    }

    static func panel(_ panel: WorkbenchPanel) -> Self {
        .tabs(id: UUID(), panels: [panel], active: panel)
    }

    static var standard: Self {
        let controls = Self.tabs(id: UUID(), panels: [.subtitles, .styles, .effects, .assets, .speechAnalysis], active: .subtitles)
        let upper = Self.split(id: UUID(), axis: .horizontal, ratio: 0.59, first: .panel(.preview), second: controls)
        return .split(id: UUID(), axis: .vertical, ratio: 0.61, first: upper, second: .panel(.timeline))
    }

    func revealingSpeechAnalysis() -> Self {
        if let existing = groups.first(where: { group($0)?.panels.contains(.speechAnalysis) == true }) {
            return selecting(.speechAnalysis, group: existing)
        }
        guard let target = groups.first(where: { group($0)?.panels.contains(.subtitles) == true }) ?? groups.first else { return self }
        return docking(.speechAnalysis, at: target, placement: .tab)
    }

    func selecting(_ panel: WorkbenchPanel, group: UUID) -> Self {
        mapNodes { node in
            guard case .tabs(let id, let panels, _) = node, id == group, panels.contains(panel) else { return node }
            return .tabs(id: id, panels: panels, active: panel)
        }
    }

    func resizing(_ id: UUID, ratio: Double) -> Self {
        let bounded = ratio.isFinite ? min(0.85, max(0.15, ratio)) : 0.5
        return mapNodes { node in
            guard case .split(let key, let axis, _, let first, let second) = node, id == key else { return node }
            return .split(id: id, axis: axis, ratio: bounded, first: first, second: second)
        }
    }

    func removing(_ panel: WorkbenchPanel) -> Self? {
        switch self {
        case .split(let id, let axis, let ratio, let a, let b):
            return switch (a.removing(panel), b.removing(panel)) {
            case (let first?, let second?): .split(id: id, axis: axis, ratio: ratio, first: first, second: second)
            case (let remaining?, nil), (nil, let remaining?): remaining
            case (nil, nil): nil
            }
        case .tabs(let id, let panels, let active):
            let remaining = panels.filter { $0 != panel }
            guard let first = remaining.first else { return nil }
            return .tabs(id: id, panels: remaining, active: panel == active ? first : active)
        }
    }

    func docking(_ panel: WorkbenchPanel, at target: UUID, placement: DockPlacement) -> Self {
        guard case .tabs(let groupID, let existing, _)? = group(target) else { return self }
        if existing.contains(panel), placement == .tab {
            return selecting(panel, group: target)
        }
        guard let reduced = removing(panel) else { return .panel(panel) }
        if reduced.group(groupID) == nil {
            return self
        }
        return reduced.mapNodes { node in
            guard case .tabs(let id, let panels, _) = node, id == target else { return node }
            if placement == .tab {
                return .tabs(id: id, panels: panels + [panel], active: panel)
            }
            let added = Self.panel(panel)
            return .split(id: UUID(), axis: placement.axis, ratio: 0.5,
                          first: placement.first ? added : node, second: placement.first ? node : added)
        }
    }

    private func mapNodes(_ transform: (DockNode) -> DockNode) -> Self {
        switch self {
        case .split(let id, let axis, let ratio, let first, let second):
            transform(.split(id: id, axis: axis, ratio: ratio,
                             first: first.mapNodes(transform), second: second.mapNodes(transform)))
        case .tabs:
            transform(self)
        }
    }
}
