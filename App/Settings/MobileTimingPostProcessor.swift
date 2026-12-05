import Foundation

struct MobileTimingPostProcessor: Codable, Equatable, Sendable {
    var leadInEnabled = true
    var leadInMilliseconds = 100
    var leadOutEnabled = true
    var leadOutMilliseconds = 350
    var adjacencyEnabled = true
    var maximumGapMilliseconds = 300
    var maximumOverlapMilliseconds = 50
    var biasPercent = 90
    var keyframeSnapEnabled = true
    var startBeforeMilliseconds = 200
    var startAfterMilliseconds = 150
    var endBeforeMilliseconds = 200
    var endAfterMilliseconds = 250

    private enum CodingKeys: String, CodingKey {
        case leadInEnabled = "LeadInEnabled"
        case leadInMilliseconds = "LeadInMilliseconds"
        case leadOutEnabled = "LeadOutEnabled"
        case leadOutMilliseconds = "LeadOutMilliseconds"
        case adjacencyEnabled = "AdjacencyEnabled"
        case maximumGapMilliseconds = "MaximumGapMilliseconds"
        case maximumOverlapMilliseconds = "MaximumOverlapMilliseconds"
        case biasPercent = "BiasPercent"
        case keyframeSnapEnabled = "KeyframeSnapEnabled"
        case startBeforeMilliseconds = "StartBeforeMilliseconds"
        case startAfterMilliseconds = "StartAfterMilliseconds"
        case endBeforeMilliseconds = "EndBeforeMilliseconds"
        case endAfterMilliseconds = "EndAfterMilliseconds"
    }
}
