import SwiftUI

struct DockSurface: View {
    let node: DockNode
    @Binding var root: DockNode
    let content: (WorkbenchPanel) -> AnyView
    @State private var dragOffset: CGFloat?
    private let design = WorkbenchDesign.shared

    var body: some View {
        switch node {
        case .split(let id, let axis, let ratio, let first, let second):
            GeometryReader { geometry in
                let horizontal = axis == .horizontal
                let available = max(0, (horizontal ? geometry.size.width : geometry.size.height) - design.metric("dockDividerSize"))
                let minimum = min(design.metric(horizontal ? "dockMinimumWidth" : "dockMinimumHeight"),
                                  available * design.metric("dockMinimumRatio"))
                let baseline = min(available - minimum, max(minimum, available * ratio))
                let leading = min(available - minimum, max(minimum, baseline + (dragOffset ?? 0)))
                let stack = horizontal ? AnyLayout(HStackLayout(spacing: 0)) : AnyLayout(VStackLayout(spacing: 0))
                stack {
                    child(first)
                        .frame(width: horizontal ? leading : nil, height: horizontal ? nil : leading)
                    DockDivider(axis: axis, available: available, baseline: baseline, minimum: minimum) { value in
                        dragOffset = value
                    } resize: { value in
                        root = root.resizing(id, ratio: value)
                    }
                    child(second)
                        .frame(width: horizontal ? available - leading : nil, height: horizontal ? nil : available - leading)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        case .tabs(let id, let panels, let active):
            VStack(spacing: 0) {
                if panels.count > 1 {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 0) {
                            ForEach(panels) { panel in
                                tab(panel, active: active, group: id)
                            }
                        }
                    }
                    .background(WorkbenchTheme.inset)
                    Divider().overlay(WorkbenchTheme.separator)
                }
                Group {
                    if active == .timeline {
                        content(active)
                            .environment(\.dockHeaderMenu, AnyView(panelActions(active, group: id)))
                    } else {
                        content(active)
                            .contextMenu { panelActions(active, group: id) }
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .background(WorkbenchTheme.panel)
            .clipShape(.rect(cornerRadius: design.metric("dockCornerRadius")))
            .overlay(RoundedRectangle(cornerRadius: design.metric("dockCornerRadius")).strokeBorder(WorkbenchTheme.separator))
            .dropDestination(for: String.self) { items, _ in
                guard let raw = items.first, let panel = WorkbenchPanel(rawValue: raw) else { return false }
                root = root.docking(panel, at: id, placement: .tab)
                return true
            }
        }
    }

    private func child(_ child: DockNode) -> AnyView {
        AnyView(DockSurface(node: child, root: $root, content: content))
    }

    private func tab(_ panel: WorkbenchPanel, active: WorkbenchPanel, group: UUID) -> some View {
        Button {
            root = root.selecting(panel, group: group)
        } label: {
            Label(panel.title, systemImage: panel.icon)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(panel == active ? WorkbenchTheme.accent : Color.secondary)
                .padding(.horizontal, 13)
                .frame(minHeight: design.metric("dockTabHeight"))
                .overlay(alignment: .bottom) {
                    if panel == active {
                        Rectangle().fill(WorkbenchTheme.accent).frame(height: design.metric("dockTabUnderlineHeight"))
                    }
                }
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("dock.\(panel.rawValue)")
        .accessibilityAddTraits(panel == active ? .isSelected : [])
        .draggable(panel.rawValue)
        .contextMenu { panelActions(panel, group: group) }
    }

    @ViewBuilder
    private func panelActions(_ panel: WorkbenchPanel, group: UUID) -> some View {
        ForEach(root.groups.filter { $0 != group }, id: \.self) { target in
            if let destination = root.group(target) {
                Menu {
                    ForEach(DockPlacement.allCases) { position in
                        Button(position.title) { root = root.docking(panel, at: target, placement: position) }
                    }
                } label: {
                    Label(destination.labelPanel.title, systemImage: destination.labelPanel.icon)
                }
            }
        }
        if root.panels.count > 1 {
            Button("隐藏面板", systemImage: "eye.slash", role: .destructive) {
                if let reduced = root.removing(panel) { root = reduced }
            }
        }
    }
}
