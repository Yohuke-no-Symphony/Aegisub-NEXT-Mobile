enum WorkbenchSheet: String, Identifiable {
    case export, videoExport, layouts, tasks, settings, assets

    var id: Self { self }
}
