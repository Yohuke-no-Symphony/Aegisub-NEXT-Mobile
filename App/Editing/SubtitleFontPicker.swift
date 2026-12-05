import SwiftUI
import UIKit

struct SubtitleFontPicker: View {
    @Environment(\.dismiss) private var dismiss
    @State private var query = ""
    let family: String?
    let apply: (String) -> Void

    var body: some View {
        NavigationStack {
            List(families, id: \.self) { name in
                Button {
                    apply(name)
                    dismiss()
                } label: {
                    HStack {
                        Text(name)
                        Spacer()
                        if name == family { Image(systemName: "checkmark") }
                    }
                }
            }
            .searchable(text: $query, prompt: "搜索字体")
            .navigationTitle("字体")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }
                }
            }
        }
    }

    private var families: [String] {
        let options = Set(UIFont.familyNames + [family].compactMap { $0 })
        return options.sorted { $0.localizedStandardCompare($1) == .orderedAscending }
            .filter { query.isEmpty || $0.localizedCaseInsensitiveContains(query) }
    }
}
