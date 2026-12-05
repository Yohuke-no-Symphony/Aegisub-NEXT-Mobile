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
    let settings = MobileSettings.shared
    @State private var folderID: String?
    @State private var collapsed: Set<String> = []
    @State private var showingFolders = false
    @State private var search = ""
    @State private var refreshID = 0
    @State private var filesAction = AssetFileAction.images
    @State private var picking = false
    @State private var fileTarget: String?
    @State private var naming: AssetLibraryCommand?
    @State private var name = ""
    @State private var operation: Task<Void, Never>?
    @State private var failure: String?

    var body: some View {
        GeometryReader { geometry in
            if let library = session.snapshot?.assetLibrary {
                let wide = geometry.size.width >= 440
                let browser = ProjectAssetBrowser(library: library, folderID: folderID, search: search)
                VStack(spacing: 0) {
                    HStack(spacing: 8) {
                        searchField
                        Button("导入图片", systemImage: "photo.badge.plus") { open(.images) }
                            .accessibilityIdentifier("assets.import")
                        if wide { modePicker }
                        Menu {
                            Button("新建文件夹", systemImage: "folder.badge.plus") { newFolder() }
                            if let folder = library.folders.first(where: { $0.id == folderID }) {
                                Menu("文件夹操作") { folderActions(folder, library) }
                            }
                            Toggle("将导入图片复制到工程", isOn: Binding(get: { library.copy }, set: { value in
                                edit(.init(action: "setCopy", copy: value))
                            }))
                            if session.projectURL != nil {
                                Button("授权工程文件夹", systemImage: "folder") { open(.projectDirectory) }
                            }
                        } label: { Label("素材操作", systemImage: "ellipsis.circle") }
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .labelStyle(.iconOnly)
                    if !wide {
                        HStack {
                            let folder = library.folders.first { $0.id == folderID }
                            Button { showingFolders.toggle() } label: {
                                HStack(spacing: 5) {
                                    Image(systemName: "folder")
                                    if let folder { Text(verbatim: library.path(for: folder)).lineLimit(1) }
                                    else { Text("根目录") }
                                    Image(systemName: showingFolders ? "chevron.up" : "chevron.down")
                                }
                            }
                            .accessibilityIdentifier("assets.folders")
                            Spacer(minLength: 2)
                            modePicker
                        }
                        .font(.footnote)
                        .padding(.horizontal, 8)
                        .padding(.bottom, 4)
                    }
                    operationStatus
                    Divider()
                    HStack(spacing: 0) {
                        if wide || showingFolders {
                            folderTree(browser, library)
                                .frame(width: wide ? min(folderWidth, geometry.size.width * 0.45) : nil)
                                .frame(maxWidth: wide ? nil : .infinity)
                            if wide { Divider() }
                        }
                        if wide || !showingFolders { contents(browser, library) }
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
                .background(WorkbenchTheme.panel)
            }
        }
        .navigationTitle("工程素材")
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("assets.panel")
        .onChange(of: session.snapshot?.id) { _, _ in
            folderID = nil
            collapsed.removeAll()
            search = ""
            showingFolders = false
            naming = nil
            operation?.cancel()
            failure = nil
            refreshID += 1
        }
        .onChange(of: session.snapshot?.assetLibrary?.folders.map(\.id)) { _, ids in
            if let folderID, ids?.contains(folderID) != true { self.folderID = nil }
        }
        .onChange(of: session.projectDirectoryAccessURL) { _, _ in refreshID += 1 }
        .fileImporter(isPresented: $picking, allowedContentTypes: filesAction.types, allowsMultipleSelection: multiple) { result in
            guard fileTarget == session.snapshot?.id else { return }
            do { picked(try result.get()) }
            catch CocoaError.userCancelled {}
            catch { failure = error.localizedDescription }
        }
        .alert("素材名称", isPresented: Binding(get: { naming != nil }, set: { if !$0 { naming = nil } }), presenting: naming) { command in
            TextField("名称", text: $name)
            Button("保存") { var update = command; update.name = name; edit(update); naming = nil }
                .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Button("取消", role: .cancel) {}
        }
    }

    private var icons: Bool { settings.value("AssetBrowser.ViewMode")?.integer == 1 }
    private var thumbnailSize: CGFloat { min(192, max(48, settings.value("AssetBrowser.ThumbnailSize")?.numeric ?? 64)) }
    private var folderWidth: CGFloat { min(640, max(80, settings.value("AssetBrowser.FolderPaneWidth")?.numeric ?? 140)) }

    private var searchField: some View {
        HStack(spacing: 5) {
            Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
            TextField("搜索素材", text: $search)
                .autocorrectionDisabled()
                .textInputAutocapitalization(.never)
                .accessibilityIdentifier("assets.search")
            if !search.isEmpty {
                Button("清除搜索", systemImage: "xmark.circle.fill") { search = "" }
                    .foregroundStyle(.secondary)
            }
        }
        .font(.footnote)
        .padding(.horizontal, 7)
        .frame(minHeight: 32)
        .background(WorkbenchTheme.inset, in: .rect(cornerRadius: 6))
        .onChange(of: search) { _, value in if !value.isEmpty { showingFolders = false } }
    }

    private var modePicker: some View {
        Picker("素材视图", selection: Binding(get: { icons }, set: { value in
            settings.set("AssetBrowser.ViewMode", .number(value ? 1 : 0))
        })) {
            Label("列表视图", systemImage: "list.bullet").tag(false)
            Label("图标视图", systemImage: "square.grid.2x2").tag(true)
        }
        .pickerStyle(.segmented)
        .labelStyle(.iconOnly)
        .frame(width: 82)
        .accessibilityIdentifier("assets.viewMode")
    }

    @ViewBuilder private var operationStatus: some View {
        if operation != nil {
            HStack {
                ProgressView()
                Button("取消") { operation?.cancel() }.disabled(session.isSavingProject)
            }
        }
        if let failure { Text(verbatim: failure).font(.footnote).foregroundStyle(WorkbenchTheme.warning) }
    }

    private func folderTree(_ browser: ProjectAssetBrowser, _ library: ProjectAssetLibrary) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("文件夹").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("新建文件夹", systemImage: "folder.badge.plus") { newFolder() }
                    .labelStyle(.iconOnly)
                    .accessibilityIdentifier("assets.addFolder")
            }
            .padding(.horizontal, 8)
            .frame(minHeight: 32)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 1) {
                    folderButton(nil)
                    ForEach(browser.folderRows(collapsed: collapsed)) { row in
                        HStack(spacing: 0) {
                            if row.hasChildren {
                                Button {
                                    if !collapsed.insert(row.id).inserted { collapsed.remove(row.id) }
                                } label: {
                                    Image(systemName: collapsed.contains(row.id) ? "chevron.right" : "chevron.down")
                                        .frame(width: 25, height: 32)
                                }
                                .accessibilityLabel(collapsed.contains(row.id) ? Text("展开") : Text("折叠"))
                            }
                            folderButton(row.folder)
                        }
                        .padding(.leading, CGFloat(min(row.depth + 1, 5)) * 7)
                        .contextMenu { folderActions(row.folder, library) }
                    }
                }
                .padding(.horizontal, 4)
            }
        }
        .background(WorkbenchTheme.inset)
    }

    private func folderButton(_ folder: ProjectAssetFolder?) -> some View {
        Button {
            folderID = folder?.id
            showingFolders = false
            search = ""
        } label: {
            HStack(spacing: 5) {
                Image(systemName: folderID == folder?.id ? "folder.fill" : "folder")
                if let folder { Text(verbatim: folder.name).lineLimit(1) }
                else { Text("根目录") }
            }
            .font(.footnote)
            .padding(.horizontal, 5)
            .frame(maxWidth: .infinity, minHeight: 34, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .background(folderID == folder?.id ? WorkbenchTheme.accent.opacity(0.2) : .clear, in: .rect(cornerRadius: 5))
        .accessibilityAddTraits(folderID == folder?.id ? .isSelected : [])
    }

    @ViewBuilder private func contents(_ browser: ProjectAssetBrowser, _ library: ProjectAssetLibrary) -> some View {
        if browser.entries.isEmpty && browser.references.isEmpty {
            Text(search.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "此文件夹中没有素材" : "没有匹配的素材")
                .font(.footnote).foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            ScrollView {
                VStack(alignment: .leading, spacing: 4) {
                    assetRows(browser.entries, library)
                    if !browser.references.isEmpty {
                        Text("工程引用的图片").font(.caption).foregroundStyle(.secondary)
                        assetRows(browser.references, library)
                    }
                }
                .padding(6)
            }
            .frame(maxWidth: .infinity)
        }
    }

    @ViewBuilder private func assetRows(_ entries: [ProjectAssetBrowser.Entry], _ library: ProjectAssetLibrary) -> some View {
        let columns = icons ? [GridItem(.adaptive(minimum: thumbnailSize + 16), alignment: .top)] : [GridItem(.flexible())]
        let directory = session.projectDirectoryURL ?? session.draftResourceDirectory
        LazyVGrid(columns: columns, spacing: icons ? 8 : 0) {
            ForEach(entries) { entry in
                Menu {
                    if let item = entry.item {
                        itemActions(item, entry.image, library)
                    } else {
                        Button("重新授权原文件", systemImage: "link") { open(.externalFile(entry.image.id)) }
                    }
                } label: {
                    ProjectAssetCell(entry: entry, directory: directory,
                                     refreshID: refreshID, icons: icons, thumbnailSize: thumbnailSize)
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier("assets.entry." + entry.id)
            }
        }
    }

    private func newFolder() { beginNaming(.init(action: "addFolder", folderId: folderID), "") }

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

    private func picked(_ urls: [URL]) {
        guard let first = urls.first else { return }
        let action = filesAction
        let folder = folderID
        let projectID = session.snapshot?.id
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
                if projectID == session.snapshot?.id { refreshID += 1 }
            } catch is CancellationError {
            } catch {
                if projectID == session.snapshot?.id { failure = error.localizedDescription }
            }
        }
    }
}
