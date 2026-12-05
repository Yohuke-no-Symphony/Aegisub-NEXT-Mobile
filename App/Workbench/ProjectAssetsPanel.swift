import SwiftUI
import UniformTypeIdentifiers

private enum AssetFileAction {
    case images, externalFile(String), projectDirectory

    var types: [UTType] {
        if case .projectDirectory = self { return [.folder] }
        return [.png, .jpeg, .gif, .bmp, .webP]
    }
}

struct ProjectAssetsPanel: View {
    let session: WorkbenchSession
    @State private var folderID: String?
    @State private var filesAction = AssetFileAction.images
    @State private var picking = false
    @State private var fileTarget: String?
    @State private var naming: AssetLibraryCommand?
    @State private var name = ""
    @State private var operation: Task<Void, Never>?
    @State private var failure: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            if let library = session.snapshot?.assetLibrary {
                HStack {
                    Button("导入图片", systemImage: "photo.badge.plus") { open(.images) }
                        .accessibilityIdentifier("assets.import")
                    Spacer()
                    Menu {
                        Button("新建文件夹", systemImage: "folder.badge.plus") { beginNaming(.init(action: "addFolder", folderId: folderID), "") }
                        Toggle("将导入图片复制到工程", isOn: Binding(get: { library.copy }, set: { value in edit(.init(action: "setCopy", copy: value)) }))
                        if session.projectURL != nil { Button("授权工程文件夹", systemImage: "folder") { open(.projectDirectory) } }
                    } label: { Label("素材操作", systemImage: "ellipsis.circle") }
                }.padding(.horizontal, 8)
                if let current = library.folders.first(where: { $0.id == folderID }) {
                    Button { folderID = current.parent } label: { Label(library.path(for: current), systemImage: "chevron.backward") }
                        .padding(.horizontal, 8)
                }
                if operation != nil {
                    HStack {
                        ProgressView()
                        Button("取消") { operation?.cancel() }.disabled(session.isSavingProject)
                    }.padding(.horizontal, 8)
                }
                if let failure { Text(failure).font(.footnote).foregroundStyle(WorkbenchTheme.warning).padding(.horizontal, 8) }
                List {
                    ForEach(library.folders.filter { $0.parent == folderID }) { folder in
                        HStack {
                            Button { folderID = folder.id } label: { Label(folder.name, systemImage: "folder") }
                            Spacer()
                            Menu { folderActions(folder, library) } label: { Image(systemName: "ellipsis.circle") }
                                .accessibilityLabel("文件夹操作")
                        }
                    }
                    ForEach(library.items.filter { $0.parent == folderID }) { item in
                        if let image = library.images.first(where: { $0.id == item.asset }) {
                            HStack {
                                VStack(alignment: .leading) {
                                    Label(item.name, systemImage: image.linked ? "link" : "photo")
                                    if image.linked {
                                        let readable = image.url(in: session.projectDirectoryURL).map { FileManager.default.isReadableFile(atPath: $0.path) } ?? false
                                        Text(readable ? "链接原文件" : "需要重新授权").font(.caption).foregroundStyle(.secondary)
                                    }
                                }
                                Spacer()
                                Menu { itemActions(item, image, library) } label: { Image(systemName: "ellipsis.circle") }
                                    .accessibilityLabel("素材操作")
                            }
                        }
                    }
                    let listed = Set(library.items.map(\.asset))
                    let linked = library.images.filter { $0.linked && !listed.contains($0.id) }
                    if folderID == nil, !linked.isEmpty {
                        Section("工程引用的图片") {
                            ForEach(linked) { image in
                                let path = image.externalPath ?? image.relativePath
                                Button { open(.externalFile(image.id)) } label: {
                                    Label(URL(filePath: path.replacingOccurrences(of: "\\", with: "/")).lastPathComponent,
                                          systemImage: "link")
                                }
                                .accessibilityHint("重新授权原文件")
                            }
                        }
                    }
                    if (folderID != nil || linked.isEmpty) && library.items.allSatisfy({ $0.parent != folderID })
                        && library.folders.allSatisfy({ $0.parent != folderID }) {
                        Text("此文件夹中没有素材").foregroundStyle(.secondary)
                    }
                }.listStyle(.plain)
            }
        }
        .navigationTitle("工程素材")
        .accessibilityIdentifier("assets.panel")
        .onChange(of: session.snapshot?.id) { _, _ in folderID = nil; operation?.cancel(); failure = nil }
        .onChange(of: session.snapshot?.assetLibrary?.folders.map(\.id)) { _, ids in
            if let folderID, ids?.contains(folderID) != true { self.folderID = nil }
        }
        .fileImporter(isPresented: $picking, allowedContentTypes: filesAction.types, allowsMultipleSelection: multiple) { result in
            guard fileTarget == session.snapshot?.id else { return }
            do { try picked(result.get()) } catch { failure = error.localizedDescription }
        }
        .alert("素材名称", isPresented: Binding(get: { naming != nil }, set: { if !$0 { naming = nil } }), presenting: naming) { command in
            TextField("名称", text: $name)
            Button("保存") { var update = command; update.name = name; edit(update); naming = nil }
                .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Button("取消", role: .cancel) {}
        }
    }

    private var multiple: Bool { if case .images = filesAction { true } else { false } }

    @ViewBuilder private func folderActions(_ folder: ProjectAssetFolder, _ library: ProjectAssetLibrary) -> some View {
        Button("改名") { beginNaming(.init(action: "renameFolder", id: folder.id), folder.name) }
        moveMenu(.init(action: "moveFolder", id: folder.id), current: folder.parent,
                 folders: library.folders.filter { library.canMove(folder: folder.id, into: $0) }, library: library)
        Button("移除文件夹", role: .destructive) { edit(.init(action: "deleteFolder", id: folder.id)) }
    }

    @ViewBuilder private func itemActions(_ item: ProjectAssetItem, _ image: ProjectAssetImage, _ library: ProjectAssetLibrary) -> some View {
        Button("在播放头插入", systemImage: "plus.rectangle.on.rectangle") { session.placeImage(item) }
        Button("改名") { beginNaming(.init(action: "renameItem", id: item.id), item.name) }
        moveMenu(.init(action: "moveItem", id: item.id), current: item.parent, folders: library.folders, library: library)
        if image.linked { Button("重新授权原文件", systemImage: "link") { open(.externalFile(image.id)) } }
        Button("移除未使用素材", role: .destructive) { edit(.init(action: "removeItem", id: item.id)) }.disabled(image.uses != 0)
    }

    private func moveMenu(_ command: AssetLibraryCommand, current: String?, folders: [ProjectAssetFolder], library: ProjectAssetLibrary) -> some View {
        Menu("移到文件夹") {
            if current != nil { Button("根目录") { edit(command) } }
            ForEach(folders.filter { $0.id != current }) { folder in
                Button(library.path(for: folder)) { var update = command; update.folderId = folder.id; edit(update) }
            }
        }
    }

    private func beginNaming(_ command: AssetLibraryCommand, _ initial: String) { name = initial; naming = command }
    private func edit(_ command: AssetLibraryCommand) { _ = session.performSceneRequest(command) }
    private func open(_ action: AssetFileAction) { guard operation == nil else { return }; filesAction = action; fileTarget = session.snapshot?.id; picking = true }

    private func picked(_ urls: [URL]) throws {
        guard let first = urls.first else { return }
        let action = filesAction
        let folder = folderID
        let copy = session.snapshot?.assetLibrary?.copy ?? true
        failure = nil
        operation = Task {
            defer { operation = nil }
            do {
                switch action {
                case .images: try await session.importImages(urls, folder: folder, copy: copy)
                case .externalFile(let id): try await session.relinkImage(id, to: first)
                case .projectDirectory: await session.authorizeProjectDirectory(first)
                }
            } catch is CancellationError {} catch { failure = error.localizedDescription }
        }
    }
}
