import Foundation

enum ProjectMediaIssue {
    case projectFolder(String)
    case relink(String)

    var message: String {
        switch self {
        case .projectFolder(let path):
            String(localized: "请选择工程文件夹以读取「\(path)」。")
        case .relink(let message):
            message
        }
    }
}
