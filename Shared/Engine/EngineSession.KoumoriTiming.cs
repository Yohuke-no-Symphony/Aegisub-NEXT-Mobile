using System.Text.Json;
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
        foreach (var range in ranges.EnumerateArray())
        {
            var start = range.RequiredTime("start");
            var end = range.RequiredTime("end");
            if (start < MediaTime.Zero || end <= start)
            {
                throw new InvalidDataException("字幕时间区间无效。");
            }
            lines.Add(new() { Start = start, End = end });
        }

        editor.ImportSubtitleLines(lines, request.RequiredString("name"));
    }
}
