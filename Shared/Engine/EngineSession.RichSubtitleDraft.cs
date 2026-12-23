using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private readonly Dictionary<Guid, (SubtitleLine Source, JsonElement Edits, SubtitleLine Preview)> subtitleProjections = [];

    private byte[] PreviewSubtitleDraft(JsonElement request)
    {
        var id = request.RequiredId("id");
        var source = FindCue(id);
        var edits = TextEdits(source, request);
        var line = source;
        var skip = 0;
        // Reuse only a verified prefix. Undo, recovery and different edits producing identical text must be distinguishable.
        if (subtitleProjections.TryGetValue(id, out var cached) && ReferenceEquals(cached.Source, source) &&
            cached.Edits.GetArrayLength() <= edits.GetArrayLength() &&
            cached.Edits.EnumerateArray().Zip(edits.EnumerateArray()).All(pair => JsonElement.DeepEquals(pair.First, pair.Second)))
        {
            line = cached.Preview;
            skip = cached.Edits.GetArrayLength();
        }
        foreach (var edit in edits.EnumerateArray().Skip(skip))
        {
            line = ProjectEditingOperations.ReplaceSubtitleTextRange(line, edit.RequiredInt("startIndex"),
                edit.RequiredInt("length"), edit.RequiredString("text"), InsertionStyle(edit));
        }
        VerifyDraftText(line, request.RequiredString("text"));
        var layer = editor.Snapshot.Layers.First(item => item.SubtitleId == id);
        subtitleProjections[id] = (source, edits.Clone(), line);
        return EngineSnapshot.Write(writer => EngineSnapshot.WriteCue(writer, line, layer, line.Style, null));
    }

    private byte[] SubtitleInsertionPreset(JsonElement request)
    {
        var line = FindCue(request.RequiredId("id"));
        var preset = ReadKaraokePreset(editor.Snapshot, line, request.RequiredString("presetId"))!;
        return EngineSnapshot.Write(writer => EngineStyle.Write(writer, new SubtitleInlineStyleOverride
        {
            Fill = preset.Fill, Stroke = preset.Stroke, StrokeWidth = preset.StrokeWidth,
            FillBlur = preset.FillBlur, StrokeBlur = preset.StrokeBlur, ShadowOffset = preset.ShadowOffset,
            ShadowBlur = preset.ShadowBlur, ShadowColor = preset.ShadowColor
        }));
    }

    private static ProjectDocument ApplyTextEdits(ProjectDocument document, Guid id, JsonElement request, string text)
    {
        var line = document.Subtitles.First(item => item.Id == id);
        foreach (var edit in TextEdits(line, request).EnumerateArray())
        {
            document = ProjectEditingOperations.ReplaceSubtitleTextRange(document, id, edit.RequiredInt("startIndex"),
                edit.RequiredInt("length"), edit.RequiredString("text"), InsertionStyle(edit));
        }
        VerifyDraftText(document.Subtitles.First(item => item.Id == id), text);
        return document;
    }

    private static JsonElement TextEdits(SubtitleLine source, JsonElement request)
    {
        if (source.Text != request.RequiredString("baseText"))
        {
            throw new InvalidDataException("字幕正文已经更改，无法应用旧草稿。");
        }
        return request.GetProperty("textEdits");
    }

    private static void VerifyDraftText(SubtitleLine line, string expected)
    {
        if (line.Text != expected)
        {
            throw new InvalidDataException("字幕草稿与编辑记录不一致。");
        }
    }

    private static SubtitleInsertionStyle? InsertionStyle(JsonElement edit)
    {
        if (edit.Field("insertionStyle") is not { ValueKind: JsonValueKind.Object } style)
        {
            return null;
        }
        // Missing states inherit from the source. An explicit {} clears just this state's range overrides.
        return new(style.Field("body") is { ValueKind: JsonValueKind.Object } body ? EngineStyle.Inline(body) : null,
            VisualInsertionStyle(style.Field("active")), VisualInsertionStyle(style.Field("inactive")));
    }

    private static KaraokeVisualStyleOverride? VisualInsertionStyle(JsonElement patch)
    {
        if (patch.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }
        var source = EngineStyle.Inline(patch);
        return new()
        {
            Fill = source.Fill, Stroke = source.Stroke, StrokeWidth = source.StrokeWidth,
            FillBlur = source.FillBlur, StrokeBlur = source.StrokeBlur, ShadowOffset = source.ShadowOffset,
            ShadowBlur = source.ShadowBlur, ShadowColor = source.ShadowColor
        };
    }
}
