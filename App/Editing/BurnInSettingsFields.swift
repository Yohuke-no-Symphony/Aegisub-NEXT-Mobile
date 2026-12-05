import SwiftUI

struct BurnInSettingsDraft: Equatable {
    var height: Int?
    var quality: BurnInQuality
    var encoder: BurnInEncoder
    var bitrateText: String
    var audioBitrate: Int?
    var muteAudio: Bool

    init(_ options: BurnInOptions = BurnInOptions()) {
        height = options.height
        quality = options.quality
        encoder = options.encoder ?? .automatic
        bitrateText = options.videoBitrate.map { (Decimal($0) / 1_000_000).description } ?? ""
        audioBitrate = options.audioBitrate
        muteAudio = options.muteAudio
    }

    var options: BurnInOptions? {
        let text = bitrateText.trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: ",", with: ".")
        var bitrate: Int?
        if !text.isEmpty {
            guard text.wholeMatch(of: /(?:[0-9]+(?:\.[0-9]{0,6})?|\.[0-9]{1,6})/) != nil,
                  let mbps = Double(text), let bps = Int(exactly: (mbps * 1_000_000).rounded()),
                  BurnInOptions.videoBitrateRange.contains(bps) else { return nil }
            bitrate = bps
        }
        return BurnInOptions(height: height, quality: quality, videoBitrate: bitrate,
                             audioBitrate: audioBitrate, muteAudio: muteAudio, encoder: encoder)
    }
}

struct BurnInSettingsFields: View {
    @Binding var draft: BurnInSettingsDraft

    var body: some View {
        Picker("分辨率", selection: $draft.height) {
            Text("跟随素材").tag(Int?.none)
            ForEach([1080, 720, 480], id: \.self) { Text("\($0)p").tag(Optional($0)) }
        }
        Picker("编码方式", selection: $draft.encoder) {
            Text("自动编码").tag(BurnInEncoder.automatic)
            Text("硬件编码").tag(BurnInEncoder.hardware)
        }
        LabeledContent("目标视频码率（Mbps）") {
            TextField("自动", text: $draft.bitrateText)
                .keyboardType(.decimalPad)
                .multilineTextAlignment(.trailing)
                .accessibilityLabel("目标视频码率（Mbps）")
                .accessibilityIdentifier("export.video.bitrate")
        }
        if let options = draft.options {
            if options.videoBitrate == nil {
                Picker("质量", selection: $draft.quality) {
                    Text("小文件").tag(BurnInQuality.small)
                    Text("均衡").tag(BurnInQuality.balanced)
                    Text("高质量").tag(BurnInQuality.high)
                }
            }
        } else {
            Text("视频码率须在 0.1 到 200 Mbps 之间。").foregroundStyle(WorkbenchTheme.warning)
        }
    }
}
