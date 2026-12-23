using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private void ApplyKoumoriTiming(JsonElement request)
    {
        if (request.RequiredId("projectId") != editor.Snapshot.Id)
        {
            throw new InvalidOperationException("当前工程与打轴预览不一致。");
        }

        var ranges = request.GetProperty("intervals");
        if (ranges.GetArrayLength() is < 1 or > 10000)
        {
            throw new InvalidDataException("自动打轴的候选数量无效。");
        }

        var lines = new List<SubtitleLine>(ranges.GetArrayLength());
        var speakers = new Dictionary<Guid, ProjectSpeaker>();
        var known = editor.Snapshot.Subtitles.Select(line => line.Id).ToHashSet();
        foreach (var range in ranges.EnumerateArray())
        {
            var start = range.RequiredTime("start");
            var end = range.RequiredTime("end");
            if (start < MediaTime.Zero || end <= start)
            {
                throw new InvalidDataException("字幕时间区间无效。");
            }
            var id = range.OptionalId("id") ?? Guid.NewGuid();
            if (!known.Add(id))
            {
                throw new InvalidOperationException("所选候选已生成字幕。");
            }
            var speakerId = range.OptionalId("speakerId");
            if (speakerId is { } identity)
            {
                var speaker = new ProjectSpeaker
                {
                    Id = identity, Name = range.RequiredString("speakerName"), Color = range.RequiredString("speakerColor")
                };
                speaker.Validate();
                if (!speakers.TryAdd(identity, speaker) && speakers[identity] != speaker)
                {
                    throw new InvalidDataException("同一说话人的名称或颜色不一致。");
                }
            }
            lines.Add(new()
            {
                Id = id, Start = start, End = end, Text = range.OptionalString("text") ?? string.Empty, SpeakerId = speakerId
            });
        }

        if (speakers.Count > 0)
        {
            editor.Apply("Add speaker subtitles", document =>
                ProjectEditingOperations.AddSpeakerSubtitles(document, speakers.Values, lines));
            return;
        }
        editor.ImportSubtitleLines(lines, request.RequiredString("name"));
    }
}
