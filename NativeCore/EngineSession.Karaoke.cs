using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private static ProjectDocument MergeKaraokeSelection(ProjectDocument document, Guid id, JsonElement request)
    {
        if (request.Field("ids").ValueKind != JsonValueKind.Array)
        {
            return ProjectEditingOperations.MergeKaraokeClips(document, id, request.RequiredId("karaokeClipId"),
                request.RequiredId("secondId"));
        }

        var selectedIds = SelectionIds(request).ToHashSet();
        var line = document.Subtitles.Single(line => line.Id == id);
        var clips = line.Karaoke.Where(clip => selectedIds.Contains(clip.Id)).ToArray();
        if (clips.Length < 2 || clips.Length != selectedIds.Count)
        {
            throw new InvalidDataException("请选择至少两个有效的计时组。");
        }

        foreach (var clip in clips.Skip(1))
        {
            document = ProjectEditingOperations.MergeKaraokeClips(document, id, clips[0].Id, clip.Id);
        }
        return document;
    }

    private ProjectDocument ApplyKaraokePreset(ProjectDocument document, Guid id, JsonElement request)
    {
        var line = document.Subtitles.Single(line => line.Id == id);
        var state = Enum.Parse<KaraokeVisualState>(request.RequiredString("karaokeState"));
        var start = request.RequiredInt("startIndex");
        var length = request.RequiredInt("length");
        var preset = ReadKaraokePreset(document, line, request.OptionalString("presetId"));
        if (length == 0 && state == KaraokeVisualState.ACTIVE)
        {
            return document with { Subtitles = document.Subtitles.Replace(line, line with { KaraokeStyle = preset }) };
        }
        if (length == 0)
        {
            start = 0;
            length = line.Text.Length;
        }
        if (preset is null)
        {
            return ProjectEditingOperations.ClearSubtitleKaraokeStyleRange(document, id, start, length, state);
        }
        var edit = new KaraokeVisualStyleEdit()
        {
            Fill = preset.Fill, Stroke = preset.Stroke, StrokeWidth = preset.StrokeWidth,
            FillBlur = preset.FillBlur, StrokeBlur = preset.StrokeBlur, ShadowX = preset.ShadowOffset.X,
            ShadowY = preset.ShadowOffset.Y, ShadowBlur = preset.ShadowBlur, ShadowColor = preset.ShadowColor
        };
        return ProjectEditingOperations.ApplySubtitleKaraokeStyleRange(document, id, start, length, state, edit);
    }

    private KaraokeHighlightStyle? ReadKaraokePreset(ProjectDocument document, SubtitleLine line, string? key)
    {
        if (key is null)
        {
            return null;
        }
        if (key == "current")
        {
            return line.KaraokeStyle ?? throw new InvalidDataException("当前字幕没有已保存的高亮预设。");
        }

        Guid presetId;
        string name;
        SubtitleStyle style;
        if (key.StartsWith("project:", StringComparison.Ordinal))
        {
            var sourceId = Guid.Parse(key["project:".Length..]);
            var source = document.Subtitles.FirstOrDefault(value => value.Id == sourceId)
                ?? throw new InvalidDataException("来源字幕样式已移除。");
            presetId = source.StylePresetId ?? source.Id;
            name = source.StyleName;
            style = source.Style;
        }
        else
        {
            presetId = Guid.Parse(key);
            var preset = ReadLibrary().Styles.Presets.FirstOrDefault(value => value.Id == presetId)
                ?? throw new InvalidDataException("找不到所选样式预设。");
            name = preset.Name;
            style = preset.Style;
        }
        var converted = SubtitleStyleScaling.ConvertUnits(style, line.Style.Scaling, document.Width, document.Height);
        return KaraokeHighlightStyle.FromStyle(presetId, name, converted);
    }
}
