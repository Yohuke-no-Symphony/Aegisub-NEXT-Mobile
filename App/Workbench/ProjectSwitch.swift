import Foundation

enum ProjectSwitch {
    case fresh
    case open(URL)
    case recent(RecentProject)
    case recover
}
