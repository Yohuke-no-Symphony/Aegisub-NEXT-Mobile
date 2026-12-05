import SwiftUI
import UIKit

enum TrackManagementAction: CaseIterable, Hashable {
    case rename, moveUp, moveDown, visibility, delete

    func label(_ target: TrackManagementTarget) -> LocalizedStringResource {
        switch self {
        case .rename: "轨道改名"
        case .moveUp: "轨道上移"
        case .moveDown: "轨道下移"
        case .visibility: target.isVisible ? "禁用轨道" : "启用轨道"
        case .delete: "删除轨道"
        }
    }

    func icon(_ target: TrackManagementTarget) -> String {
        switch self {
        case .rename: "pencil"
        case .moveUp: "arrow.up"
        case .moveDown: "arrow.down"
        case .visibility: target.isVisible ? "eye.slash" : "eye"
        case .delete: "trash"
        }
    }

    func enabled(_ target: TrackManagementTarget) -> Bool {
        switch self {
        case .moveUp: target.index > 0
        case .moveDown: target.index + 1 < target.trackCount
        default: true
        }
    }
}

struct TrackManagementMenu: View {
    let target: TrackManagementTarget
    let perform: (TrackManagementAction, TrackManagementTarget) -> Void

    var body: some View {
        ForEach(TrackManagementAction.allCases, id: \.self) { action in
            Button(role: action == .delete ? .destructive : nil) {
                perform(action, target)
            } label: {
                Label(String(localized: action.label(target)), systemImage: action.icon(target))
            }
            .disabled(!action.enabled(target))
        }
    }
}

struct TrackManagementDialogs {
    var rename: TrackManagementTarget?
    var delete: TrackManagementTarget?
    var name = ""

    @MainActor mutating func perform(_ action: TrackManagementAction, target: TrackManagementTarget, session: WorkbenchSession) {
        switch action {
        case .rename:
            name = target.name
            rename = target
        case .moveUp: session.moveTrack(target, by: -1)
        case .moveDown: session.moveTrack(target, by: 1)
        case .visibility: session.setTrackVisibility(target, visible: !target.isVisible)
        case .delete:
            if target.clipCount == 0 { session.removeTrack(target) }
            else { delete = target }
        }
    }
}

extension View {
    func trackManagementDialogs(session: WorkbenchSession, state: Binding<TrackManagementDialogs>) -> some View {
        let renaming = Binding(get: { state.wrappedValue.rename != nil }, set: { if !$0 { state.wrappedValue.rename = nil } })
        let deleting = Binding(get: { state.wrappedValue.delete != nil }, set: { if !$0 { state.wrappedValue.delete = nil } })
        return alert("轨道改名", isPresented: renaming, presenting: state.wrappedValue.rename) { target in
            TextField("轨道名称", text: state.name)
            Button("保存") { session.renameTrack(target, to: state.wrappedValue.name) }
                .disabled(state.wrappedValue.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Button("取消", role: .cancel) {}
        }
        .alert("删除轨道", isPresented: deleting, presenting: state.wrappedValue.delete) { target in
            Button("删除", role: .destructive) { session.removeTrack(target) }
            Button("取消", role: .cancel) {}
        } message: { target in
            Text("「\(target.name)」包含 \(target.clipCount) 个片段，删除时会一并移除。")
        }
    }
}
