using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    partial void HandleSubtitleCommand(JsonElement request, string kind, ref bool handled)
    {
        handled = true;
        switch (kind)
        {
            case "splitSubtitle":
                EditSubtitle(request, "Split subtitle", (document, id) =>
                {
                    var split = ProjectEditingOperations.SplitSubtitleClip(document, id, request.RequiredTime("time"));
                    return !ReferenceEquals(split, document) ? split :
                        throw new InvalidOperationException("播放头须位于字幕起止之间。");
                });
                break;
            case "mergeSubtitles":
                editor.Apply("Merge subtitles", document => MergeSubtitles(document, request));
                break;
            case "removeSubtitles":
                editor.RemoveClips(SelectionLayers(request));
                break;
            case "shiftSubtitles":
                editor.ShiftClips(SelectionLayers(request), request.RequiredTime("time"));
                break;
            case "tagSubtitles":
                var ids = SelectionIds(request);
                var tagId = request.OptionalId("colorTagId");
                if (tagId is { } templateId && request.OptionalString("name") is { } name)
                {
                    editor.ApplySubtitleColorTag(ids, new()
                    {
                        Id = templateId, Name = name, ColorHex = request.RequiredString("colorHex")
                    });
                }
                else
                {
                    editor.SetSubtitleColorTag(ids, tagId);
                }
                break;
            case "editSubtitleSpan":
                EditSubtitle(request, "Edit subtitle formatting", (document, id) => ApplySpan(document, id, request));
                break;
            case "toggleKaraoke":
                EditSubtitle(request, "Toggle karaoke", (document, id) =>
                    ProjectEditingOperations.SetSubtitleKaraokeEnabled(document, id,
                        request.OptionalBool("isEnabled") ?? false));
                break;
            case "generateKaraokeTiming":
                EditSubtitle(request, "Generate karaoke timing", ProjectEditingOperations.GenerateSubtitleKaraokeClips);
                break;
            case "applyKaraokePreset":
                EditSubtitle(request, "Apply karaoke visual style", (document, id) => ApplyKaraokePreset(document, id, request));
                break;
            case "createKaraokeClip":
                EditSubtitle(request, "Create karaoke timing", (document, id) =>
                {
                    var offset = document.Layers.Single(layer => layer.SubtitleId == id).AnimationOffset;
                    return ProjectEditingOperations.CreateKaraokeClip(document, id, request.RequiredInt("startIndex"),
                        request.RequiredInt("length"), request.RequiredTime("start") + offset, request.RequiredTime("end") + offset);
                });
                break;
            case "updateKaraokeClip":
                EditSubtitle(request, "Edit karaoke range", (document, id) =>
                {
                    var offset = document.Layers.Single(layer => layer.SubtitleId == id).AnimationOffset;
                    var clipId = request.RequiredId("karaokeClipId");
                    var clip = document.Subtitles.Single(cue => cue.Id == id).Karaoke.Single(value => value.Id == clipId);
                    var start = request.OptionalTime("start") is { } begin ? begin + offset : clip.Start;
                    var end = request.OptionalTime("time") is { } duration ? start + duration :
                        request.OptionalTime("end") is { } finish ? finish + offset : clip.End;
                    return ProjectEditingOperations.SetKaraokeClipRange(document, id, clipId, start, end,
                        request.OptionalBool("linked") ?? false);
                });
                break;
            case "karaokeLeadingDelay":
                EditSubtitle(request, "Edit karaoke leading delay", (document, id) =>
                    ProjectEditingOperations.SetKaraokeLeadingDelay(document, id, request.RequiredTime("start"),
                        document.Layers.Single(layer => layer.SubtitleId == id).AnimationOffset));
                break;
            case "splitKaraokeClip":
                EditSubtitle(request, "Split karaoke timing into graphemes", (document, id) =>
                    ProjectEditingOperations.SplitKaraokeClipIntoGraphemes(document, id, request.RequiredId("karaokeClipId")));
                break;
            case "mergeKaraokeClips":
                EditSubtitle(request, "Merge karaoke timings", (document, id) =>
                    MergeKaraokeSelection(document, id, request));
                break;
            case "removeKaraokeClip":
            case "karaokeHighlightKind":
                EditSubtitle(request, "Edit karaoke timing", (document, id) => EditKaraokeSegment(document, id, request));
                break;
            default:
                handled = false;
                break;
        }
    }

    private void EditSubtitle(JsonElement request, string label, Func<ProjectDocument, Guid, ProjectDocument> edit)
    {
        var id = request.RequiredId("id");
        editor.Apply(label, document =>
        {
            if (request.OptionalString("draftText") is { } draft)
            {
                document = ApplySubtitleDraft(document, id, draft, request);
            }

            return edit(document, id);
        });
    }

    private static ProjectDocument ApplySpan(ProjectDocument document, Guid id, JsonElement request)
    {
        var start = request.RequiredInt("startIndex");
        var length = request.RequiredInt("length");
        var style = request.Field("style");
        var clear = style.ValueKind == JsonValueKind.Undefined;
        if (request.OptionalString("karaokeState") is { } stateName)
        {
            var state = Enum.Parse<KaraokeVisualState>(stateName);
            return clear
                ? ProjectEditingOperations.ClearSubtitleKaraokeStyleRange(document, id, start, length, state)
                : ProjectEditingOperations.ApplySubtitleKaraokeStyleRange(document, id, start, length, state, new KaraokeVisualStyleEdit()
                {
                    Fill = EngineStyle.ParseColor(style.OptionalString("colorHex")),
                    Stroke = EngineStyle.ParseColor(style.OptionalString("outlineColorHex")),
                    StrokeWidth = style.OptionalDouble("outlineWidth"),
                    FillBlur = style.OptionalDouble("fillBlur"),
                    StrokeBlur = style.OptionalDouble("outlineBlur"),
                    ShadowColor = EngineStyle.ParseColor(style.OptionalString("shadowColorHex")),
                    ShadowX = style.OptionalDouble("shadowX"),
                    ShadowY = style.OptionalDouble("shadowY"),
                    ShadowBlur = style.OptionalDouble("shadowBlur")
                });
        }

        return clear
            ? ProjectEditingOperations.ClearSubtitleInlineStyle(document, id, start, length)
            : ProjectEditingOperations.ApplySubtitleInlineStyle(document, id, start, length, EngineStyle.Inline(style));
    }

    private static ProjectDocument EditKaraokeSegment(ProjectDocument document, Guid id, JsonElement request)
    {
        var line = document.Subtitles.Single(cue => cue.Id == id);
        var clip = line.Karaoke.Single(segment => segment.Id == request.RequiredId("karaokeClipId"));
        var segments = request.OptionalString("highlightKind") is { } kind
            ? line.Karaoke.Replace(clip, clip with { HighlightKind = Enum.Parse<KaraokeHighlightKind>(kind) })
            : line.Karaoke.Remove(clip);
        return document with { Subtitles = document.Subtitles.Replace(line, line with { Karaoke = segments }) };
    }

    private static Guid[] SelectionIds(JsonElement request) =>
        request.GetProperty("ids").EnumerateArray().Select(item => item.GetGuid()).Distinct().ToArray();

    private static ProjectDocument MergeSubtitles(ProjectDocument document, JsonElement request)
    {
        var ids = SelectionIds(request);
        if (request.Field("drafts") is { ValueKind: JsonValueKind.Object } drafts)
        {
            foreach (var draft in drafts.EnumerateObject())
            {
                var id = Guid.Parse(draft.Name);
                if (!ids.Contains(id))
                {
                    throw new ArgumentException("正文草稿须属于所选字幕。");
                }

                document = ApplySubtitleDraft(document, id, draft.Value.GetString() ?? string.Empty,
                    request.Field("richDrafts") is { ValueKind: JsonValueKind.Object } rich ? rich.Field(draft.Name) : default);
            }
        }

        return ProjectEditingOperations.MergeSubtitles(document, ids);
    }

    private Guid[] SelectionLayers(JsonElement request)
    {
        var selection = SelectionIds(request).ToHashSet();
        var layers = editor.Snapshot.Layers.Where(layer => layer.SubtitleId is { } id && selection.Contains(id))
            .Select(layer => layer.Id).ToArray();
        return layers.Length == selection.Count ? layers : throw new KeyNotFoundException("所选字幕已不存在。");
    }

    private static ProjectDocument ApplySubtitleDraft(ProjectDocument document, Guid id, string text, JsonElement request)
    {
        if (request.ValueKind == JsonValueKind.Object && request.Field("textEdits").ValueKind != JsonValueKind.Undefined)
        {
            return ApplyTextEdits(document, id, request, text);
        }
        var oldText = document.Subtitles.First(line => line.Id == id).Text;
        if (string.Equals(oldText, text, StringComparison.Ordinal))
        {
            return document;
        }

        var start = 0;
        while (start < oldText.Length && start < text.Length && oldText[start] == text[start])
        {
            start++;
        }

        var oldBoundaries = StringInfo.ParseCombiningCharacters(oldText).Append(oldText.Length).ToHashSet();
        var newBoundaries = StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToHashSet();
        while (!oldBoundaries.Contains(start) || !newBoundaries.Contains(start))
        {
            start--;
        }

        var oldEnd = oldText.Length;
        var newEnd = text.Length;
        while (oldEnd > start && newEnd > start && oldText[oldEnd - 1] == text[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        while (!oldBoundaries.Contains(oldEnd) || !newBoundaries.Contains(newEnd))
        {
            oldEnd++;
            newEnd++;
        }

        return ProjectEditingOperations.ReplaceSubtitleTextRange(document, id, start, oldEnd - start, text[start..newEnd]);
    }
}
