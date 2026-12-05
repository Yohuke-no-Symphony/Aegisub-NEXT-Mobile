using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal static partial class EngineSnapshot
{
    static partial void WriteColorTags(Utf8JsonWriter writer, ProjectDocument document)
    {
        writer.WriteStartArray("colorTags");
        foreach (var tag in document.ColorTags)
        {
            writer.WriteStartObject();
            writer.WriteString("id", tag.Id);
            writer.WriteString("name", tag.Name);
            writer.WriteString("colorHex", tag.ColorHex);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    static partial void WriteSubtitleDetails(Utf8JsonWriter writer, SubtitleLine cue, ProjectLayer layer)
    {
        if (cue.ColorTagId is { } tag)
        {
            writer.WriteString("colorTagId", tag);
        }

        WriteTime(writer, "animationOffset", layer.AnimationOffset);
        WriteKaraokeClips(writer, "karaoke", cue.Karaoke);
        WriteKaraokeClips(writer, "inactiveKaraoke", cue.InactiveKaraoke);
        if (cue.KaraokeStyle is { } highlight)
        {
            writer.WriteString("karaokePresetId", highlight.PresetId);
            writer.WriteString("karaokePresetName", highlight.PresetName);
            WriteKaraokeStyle(writer, "karaokeHighlightStyle", new KaraokeVisualStyleOverride()
            {
                Fill = highlight.Fill, Stroke = highlight.Stroke, StrokeWidth = highlight.StrokeWidth,
                FillBlur = highlight.FillBlur, StrokeBlur = highlight.StrokeBlur, ShadowOffset = highlight.ShadowOffset,
                ShadowBlur = highlight.ShadowBlur, ShadowColor = highlight.ShadowColor
            });
        }
        writer.WriteStartArray("karaokeStyleSpans");
        foreach (var span in cue.KaraokeStyleSpans)
        {
            writer.WriteStartObject();
            writer.WriteNumber("startIndex", span.Utf16Start);
            writer.WriteNumber("length", span.Utf16Length);
            WriteKaraokeStyle(writer, "active", span.ActiveStyle);
            WriteKaraokeStyle(writer, "inactive", span.InactiveStyle);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteKaraokeClips(Utf8JsonWriter writer, string name, ImmutableArray<KaraokeSegment> clips)
    {
        writer.WriteStartArray(name);
        foreach (var clip in clips)
        {
            writer.WriteStartObject();
            writer.WriteString("id", clip.Id);
            writer.WriteNumber("startIndex", clip.Utf16Start);
            writer.WriteNumber("length", clip.Utf16Length);
            WriteTime(writer, "start", clip.Start);
            WriteTime(writer, "end", clip.End);
            writer.WriteString("highlightKind", clip.HighlightKind.ToString());
            writer.WriteString("colorHex", EngineStyle.ToHex(clip.HighlightColor));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteKaraokeStyle(Utf8JsonWriter writer, string name, KaraokeVisualStyleOverride? style)
    {
        if (style is null)
        {
            return;
        }

        writer.WritePropertyName(name);
        EngineStyle.Write(writer, new SubtitleInlineStyleOverride()
        {
            Fill = style.Fill, Stroke = style.Stroke, StrokeWidth = style.StrokeWidth,
            FillBlur = style.FillBlur, StrokeBlur = style.StrokeBlur, ShadowOffset = style.ShadowOffset,
            ShadowBlur = style.ShadowBlur, ShadowColor = style.ShadowColor
        });
    }
}
