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
            case "removeClips":
                editor.RemoveClips(SelectionIds(request));
                handled = true;
                break;
            case "applyTimingPostProcessor":
                ApplyTimelineTimingPostProcessor(request);
                handled = true;
                break;
        }
    }

    private bool TryUpdateLayerTiming(JsonElement request)
    {
        var id = request.RequiredId("id");
        var trackId = request.RequiredId("trackId");
        var document = editor.Snapshot;
        var layer = document.Layers.FirstOrDefault(clip => clip.Id == id)
            ?? throw new KeyNotFoundException("片段不存在。");
        var move = request.OptionalBool("isEnabled") == true;
        var start = request.OptionalTime("start");
        var end = request.OptionalTime("end");
        if (move && start.HasValue != end.HasValue)
        {
            var duration = layer.End - layer.Start;
            start ??= end - duration;
            end ??= start + duration;
        }

        var newStart = start ?? throw new InvalidDataException("Missing start.");
        var newEnd = end ?? throw new InvalidDataException("Missing end.");
        if (newStart < newEnd && (!move || newEnd - newStart == layer.End - layer.Start) &&
            document.Layers.Any(other => other.TrackId == trackId && other.Id != id &&
                newStart < other.End && other.Start < newEnd))
        {
            return false;
        }

        editor.MoveClip(id, trackId, newStart, newEnd, TimelineEditMode.CROP, move);
        return true;
    }

    private bool TryAppendCue(JsonElement request)
    {
        var start = request.RequiredTime("start");
        var end = request.OptionalTime("end") ?? start + new MediaTime(2);
        var text = request.RequiredString("text");
        var document = editor.Snapshot;
        var trackId = request.OptionalId("trackId") ?? document.Tracks.FirstOrDefault()?.Id;
        if (end > start && trackId is { } target)
        {
            var next = document.Layers.Where(clip => clip.TrackId == target && clip.End > start)
                .MinBy(clip => clip.Start);
            if (next is not null)
            {
                if (next.Start <= start)
                {
                    return false;
                }
                if (next.Start < end)
                {
                    end = next.Start;
                }
            }
        }

        editor.AddSubtitle(start, end, text, trackId);
        return true;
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
