enum WorkbenchSheet: String, Identifiable {
    case export, videoExport, layouts, tasks, settings

    var id: Self { self }
}
