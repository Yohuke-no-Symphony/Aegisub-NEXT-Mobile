struct ScenePreviewGeometryRequest: Encodable {
    var kind = "sceneGeometry"
    let projectDirectory: String?
    let layerId: String?
    let rangeId: String?
    let time: MediaTimestamp
    let point: ScenePointValue?
    let ids: [String]?
}
