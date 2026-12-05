import Foundation

struct ProjectMediaReference: Decodable, Hashable {
    let assetId: String?
    let relativePath: String?
    let externalPath: String?
    let videoStreamIndex: Int?
    let audioStreamIndex: Int?
    let playbackOrigin: MediaTimestamp?
}
