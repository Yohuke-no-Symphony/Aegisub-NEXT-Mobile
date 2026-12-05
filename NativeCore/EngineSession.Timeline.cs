using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application.Timing;
using AegiNext.Core.Editing;
using AegiNext.Core.Media;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    partial void HandleTimelineCommand(JsonElement request, string kind, ref bool handled)
    {
        switch (kind)
        {
            case "moveTrack":
                editor.MoveTrack(request.RequiredId("trackId"), request.RequiredInt("index"));
                handled = true;
                break;
            case "removeTrack":
                editor.RemoveTrack(request.RequiredId("trackId"));
                handled = true;
                break;
            case "updateLayerTiming":
                editor.MoveClip(request.RequiredId("id"), request.RequiredId("trackId"), request.RequiredTime("start"),
                    request.RequiredTime("end"), TimelineEditMode.CROP, request.OptionalBool("isEnabled") == true);
                handled = true;
                break;
            case "applyTimingPostProcessor":
                ApplyTimelineTimingPostProcessor(request);
                handled = true;
                break;
        }
    }

    private void ApplyTimelineTimingPostProcessor(JsonElement request)
    {
        var configuration = request.Field("parameters");
        var defaults = new TimingPostProcessorOptions();
        var options = defaults with
        {
            LeadInEnabled = configuration.OptionalBool("leadInEnabled") ?? defaults.LeadInEnabled,
            LeadInMilliseconds = configuration.OptionalInt("leadInMilliseconds") ?? defaults.LeadInMilliseconds,
            LeadOutEnabled = configuration.OptionalBool("leadOutEnabled") ?? defaults.LeadOutEnabled,
            LeadOutMilliseconds = configuration.OptionalInt("leadOutMilliseconds") ?? defaults.LeadOutMilliseconds,
            AdjacencyEnabled = configuration.OptionalBool("adjacencyEnabled") ?? defaults.AdjacencyEnabled,
            MaximumGapMilliseconds = configuration.OptionalInt("maximumGapMilliseconds") ?? defaults.MaximumGapMilliseconds,
            MaximumOverlapMilliseconds = configuration.OptionalInt("maximumOverlapMilliseconds") ?? defaults.MaximumOverlapMilliseconds,
            BiasPercent = configuration.OptionalInt("biasPercent") ?? defaults.BiasPercent,
            KeyframeSnapEnabled = configuration.OptionalBool("keyframeSnapEnabled") ?? false,
            StartBeforeMilliseconds = configuration.OptionalInt("startBeforeMilliseconds") ?? defaults.StartBeforeMilliseconds,
            StartAfterMilliseconds = configuration.OptionalInt("startAfterMilliseconds") ?? defaults.StartAfterMilliseconds,
            EndBeforeMilliseconds = configuration.OptionalInt("endBeforeMilliseconds") ?? defaults.EndBeforeMilliseconds,
            EndAfterMilliseconds = configuration.OptionalInt("endAfterMilliseconds") ?? defaults.EndAfterMilliseconds
        };
        var selected = request.OptionalId("id");
        var style = request.OptionalString("name");
        var index = ReadTimelineVideoIndex(request.OptionalString("source"));
        editor.Apply("Apply timing post-processor", document =>
        {
            var names = document.Subtitles.Select(line => line.StyleName)
                .Where(name => style is null || string.Equals(name, style, StringComparison.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return TimingPostProcessor.Process(document, options, names, selected is { } id ? new HashSet<Guid> { id } : null, index);
        });
    }

    private static VideoTimingIndex? ReadTimelineVideoIndex(string? encoded)
    {
        if (encoded is null)
        {
            return null;
        }
        using var json = JsonDocument.Parse(encoded, requestOptions);
        var times = json.RootElement.GetProperty("frameTimes").EnumerateArray().Select(EngineRequest.Time).ToImmutableArray();
        var keys = json.RootElement.GetProperty("keyframes").EnumerateArray().Select(item => item.GetInt32()).ToImmutableArray();
        return new VideoTimingIndex(times, keys);
    }
}
