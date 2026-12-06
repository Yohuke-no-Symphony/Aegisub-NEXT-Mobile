using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class VideoBurnInSettings
{
    internal VideoBurnInSettings(JsonObject options, MediaStreamInfo video, int channels)
    {
        var preset = options["videoPreset"] as JsonObject ?? options;
        var settings = preset["settings"] as JsonObject ?? preset;
        var (inputWidth, inputHeight) = video.Rotation is 90 or 270 ? (video.Height, video.Width) : (video.Width, video.Height);
        if (inputWidth <= 0 || inputHeight <= 0)
        {
            throw new InvalidDataException("视频轨道没有有效的画面尺寸。");
        }
        var ratio = Math.Min(1.0, Math.Max(2, settings["height"]?.GetValue<int>() ?? inputHeight) / (double)inputHeight);
        Width = Math.Max(2, (int)(inputWidth * ratio / 2) * 2);
        Height = Math.Max(2, (int)(inputHeight * ratio / 2) * 2);
        VideoDurationUs = video.DurationUs;
        var quality = settings["quality"]?.ToString()?.ToLowerInvariant();
        var baseRate = quality switch
        {
            "high" => 14_000_000,
            "small" => 3_000_000,
            _ when int.TryParse(quality ?? settings["crf"]?.ToString(), out var crf) => crf < 19 ? 14_000_000 : crf > 24 ? 3_000_000 : 7_000_000,
            _ => 7_000_000
        };
        var mode = settings["rateControlMode"]?.ToString()?.ToLowerInvariant();
        var useBitrate = preset["settings"] is null || mode is "cbr" or "vbr";
        var bitrate = useBitrate ? settings["videoBitrate"]?.GetValue<int>() : null;
        VideoBitrate = bitrate ?? (int)Math.Max(350_000, baseRate * (Width / 1920.0) * (Height / 1080.0));
        if (VideoBitrate is < 100_000 or > 200_000_000)
        {
            throw new InvalidDataException("视频码率须在 0.1 到 200 Mbps 之间。");
        }

        Mute = settings["muteAudio"]?.GetValue<bool>() == true || string.Equals(settings["audioMode"]?.ToString(), "none", StringComparison.OrdinalIgnoreCase);
        Hardware = string.Equals((settings["encoder"] ?? settings["encodingMode"])?.ToString(), "hardware", StringComparison.OrdinalIgnoreCase);
        AudioBitrate = Math.Min(channels == 1 ? 160_000 : 320_000, settings["audioBitrate"]?.GetValue<int>() ?? (channels == 1 ? 96_000 : 160_000));
        if (!Mute && AudioBitrate <= 0)
        {
            throw new InvalidDataException("音频码率必须大于零。");
        }
    }

    internal int Width { get; }
    internal int Height { get; }
    internal long VideoDurationUs { get; }
    internal int VideoBitrate { get; }
    internal int AudioBitrate { get; }
    internal bool Mute { get; }
    internal bool Hardware { get; }
}
