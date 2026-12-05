import Foundation

struct DockPreset: Codable, Identifiable, Equatable {
    var id = UUID()
    var name: String
    var root: DockNode
}
