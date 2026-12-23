using System.Buffers;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal static partial class EngineSnapshot
{
    static partial void WriteSubtitleDetails(Utf8JsonWriter writer, SubtitleLine cue, ProjectLayer layer);

    static partial void WriteColorTags(Utf8JsonWriter writer, ProjectDocument document);

    static partial void WriteSceneTracks(Utf8JsonWriter writer, ProjectDocument document);

    internal static byte[] State(ProjectEditor editor, EffectLibrarySnapshot library, ClipPasteResult? pasted = null,
        bool clipEditRejected = false)
    {
        var document = editor.Snapshot;
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("id", document.Id);
            writer.WriteString("name", document.Name);
            writer.WriteNumber("width", document.Width);
            writer.WriteNumber("height", document.Height);
            WriteTime(writer, "frameRate", new(document.FrameRate.Numerator, document.FrameRate.Denominator));
            writer.WriteBoolean("canUndo", editor.CanUndo);
            writer.WriteBoolean("canRedo", editor.CanRedo);
            if (clipEditRejected)
            {
                writer.WriteBoolean("clipEditRejected", true);
            }
            if (pasted is not null)
            {
                writer.WriteStartObject("pastedClips");
                writer.WriteString("primaryId", pasted.PrimaryId);
                writer.WriteStartArray("layerIds");
                foreach (var id in pasted.LayerIds)
                {
                    writer.WriteStringValue(id);
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            WriteMedia(writer, document);
            WriteAssetLibrary(writer, document);
            WriteFonts(writer, document);
            WriteTracks(writer, document);
            WriteSceneTracks(writer, document);
            WriteColorTags(writer, document);
            WritePresets(writer, library);
            writer.WriteEndObject();
        });
    }

    internal static byte[] Frame(PreparedProjectScene scene, MediaTime time, bool convertStyleToCanvasUnits = false)
    {
        var document = scene.Document;
        var layers = SceneEvaluator.Evaluate(scene, time);
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("width", document.Width);
            writer.WriteNumber("height", document.Height);
            writer.WriteStartArray("cues");
            foreach (var layer in layers)
            {
                if (layer.Subtitle is { } cue)
                {
                    var style = cue.Style with
                    {
                        Fill = layer.HasFillAnimation ? layer.Fill : cue.Style.Fill,
                        Stroke = layer.HasStrokeAnimation ? layer.Stroke : cue.Style.Stroke,
                        StrokeWidth = layer.HasStrokeWidthAnimation ? layer.StrokeWidth : cue.Style.StrokeWidth,
                        FontSize = layer.HasFontSizeAnimation ? layer.FontSize : cue.Style.FontSize
                    };
                    if (convertStyleToCanvasUnits)
                    {
                        style = SubtitleStyleScaling.ToCanvasUnits(style, document.Width, document.Height);
                    }
                    WriteCue(writer, cue, layer.Source, style, layer);
                }
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    internal static void WriteTime(Utf8JsonWriter writer, string name, MediaTime time)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("numerator", time.Numerator);
        writer.WriteNumber("denominator", time.Denominator);
        writer.WriteEndObject();
    }

    internal static byte[] Write(Action<Utf8JsonWriter> action)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        action(writer);
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteMedia(Utf8JsonWriter writer, ProjectDocument document)
    {
        if (document.Media is not { } media)
        {
            writer.WriteNull("media");
            return;
        }

        var asset = document.Assets.First(value => value.Id == media.AssetId);
        writer.WriteStartObject("media");
        writer.WriteString("assetId", asset.Id);
        writer.WriteString("relativePath", asset.RelativePath);
        writer.WriteString("externalPath", asset.ExternalPath);
        if (media.VideoStreamIndex is { } video)
        {
            writer.WriteNumber("videoStreamIndex", video);
        }
        if (media.AudioStreamIndex is { } audio)
        {
            writer.WriteNumber("audioStreamIndex", audio);
        }
        WriteTime(writer, "playbackOrigin", media.PlaybackOrigin ?? media.MediaOrigin);
        WriteTime(writer, "mediaOrigin", media.MediaOrigin);
        writer.WriteEndObject();
    }

    private static void WriteTracks(Utf8JsonWriter writer, ProjectDocument document)
    {
        var subtitles = document.Subtitles.ToDictionary(cue => cue.Id);
        var layersByTrack = document.Layers.Where(layer => layer.SubtitleId.HasValue).ToLookup(layer => layer.TrackId);
        writer.WriteStartArray("speakers");
        foreach (var speaker in document.Speakers)
        {
            writer.WriteStartObject();
            writer.WriteString("id", speaker.Id);
            writer.WriteString("name", speaker.Name);
            writer.WriteString("color", speaker.Color);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("tracks");
        foreach (var track in document.Tracks)
        {
            writer.WriteStartObject();
            writer.WriteString("id", track.Id);
            writer.WriteString("name", track.Name);
            if (track.SpeakerId is { } speakerId)
            {
                writer.WriteString("speakerId", speakerId);
            }
            writer.WriteStartArray("cues");
            foreach (var layer in layersByTrack[track.Id].OrderBy(layer => layer.Start))
            {
                var cue = subtitles[layer.SubtitleId!.Value];
                WriteCue(writer, cue, layer, cue.Style, null);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteFonts(Utf8JsonWriter writer, ProjectDocument document)
    {
        writer.WriteStartArray("fontPaths");
        foreach (var asset in document.Assets.Where(asset => asset.Kind == ProjectAssetKind.FONT))
        {
            writer.WriteStartObject();
            writer.WriteString("relativePath", asset.RelativePath);
            writer.WriteString("externalPath", asset.ExternalPath);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    internal static void WriteCue(Utf8JsonWriter writer, SubtitleLine cue, ProjectLayer layer, SubtitleStyle style, EvaluatedLayer? evaluated)
    {
        writer.WriteStartObject();
        writer.WriteString("id", cue.Id);
        writer.WriteString("layerId", layer.Id);
        writer.WriteString("text", cue.Text);
        if (cue.SpeakerId is { } speakerId)
        {
            writer.WriteString("speakerId", speakerId);
        }
        writer.WriteString("styleName", cue.StyleName);
        if (evaluated is null)
        {
            WriteSubtitleDetails(writer, cue, layer);
        }
        WriteTime(writer, "start", layer.Start);
        WriteTime(writer, "end", layer.End);
        writer.WritePropertyName("style");
        EngineStyle.Write(writer, style);
        writer.WriteStartArray("inlineStyles");
        foreach (var span in cue.InlineSpans)
        {
            writer.WriteStartObject();
            writer.WriteNumber("startIndex", span.Utf16Start);
            writer.WriteNumber("length", span.Utf16Length);
            writer.WritePropertyName("style");
            EngineStyle.Write(writer, span.Style);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        WriteEffects(writer, evaluated is null ? layer.Effects : []);

        if (evaluated is not null)
        {
            writer.WriteNumber("opacity", evaluated.Opacity);
            writer.WriteStartObject("transform");
            writer.WriteNumber("x", evaluated.Transform.X);
            writer.WriteNumber("y", evaluated.Transform.Y);
            writer.WriteNumber("scaleX", evaluated.Transform.ScaleX);
            writer.WriteNumber("scaleY", evaluated.Transform.ScaleY);
            writer.WriteNumber("rotation", evaluated.Transform.Rotation);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteEffects(Utf8JsonWriter writer, IEnumerable<EffectInstance> effects)
    {
        writer.WriteStartArray("effects");
        foreach (var effect in effects)
        {
            writer.WriteStartObject();
            writer.WriteString("id", effect.Id);
            writer.WriteString("name", effect.Name);
            writer.WriteString("source", effect.Source);
            WriteTime(writer, "start", effect.Start);
            WriteTime(writer, "end", effect.End);
            writer.WriteBoolean("isEnabled", effect.IsEnabled);
            EngineParameters.Write(writer, effect.Parameters);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    internal static byte[] EffectLibrary(EffectLibrarySnapshot library) => Write(writer => WriteEffectLibrary(writer, library));

    internal static void WriteEffectLibrary(Utf8JsonWriter writer, EffectLibrarySnapshot library)
    {
        writer.WriteStartObject();
        writer.WriteString("revision", library.Revision);
        WritePresets(writer, library);
        using var exports = JsonDocument.Parse(AegiNext.Export.Presets.VideoExportPresetStore.Serialize(library.ExportPresets));
        writer.WritePropertyName("exportPresets");
        exports.RootElement.GetProperty("presets").WriteTo(writer);
        writer.WriteStartArray("fontFamilies");
        foreach (var family in library.FontFamilies)
        {
            writer.WriteStringValue(family.FamilyName);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WritePresets(Utf8JsonWriter writer, EffectLibrarySnapshot library)
    {
        writer.WriteStartArray("stylePresets");
        foreach (var style in library.Styles.Presets)
        {
            writer.WriteStartObject();
            writer.WriteString("id", style.Id);
            writer.WriteString("name", style.Name);
            writer.WritePropertyName("style");
            EngineStyle.Write(writer, style.Style);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("effectPresets");
        foreach (var template in BuiltinEffectScripts.Templates)
        {
            WriteEffectPreset(writer, "builtin:" + template.Script.Id, template.Script.Id, template.Source);
        }
        foreach (var effect in library.Effects.Presets)
        {
            WriteEffectPreset(writer, effect.Id.ToString("D"), effect.Name, effect.Source);
        }
        writer.WriteEndArray();
    }

    private static void WriteEffectPreset(Utf8JsonWriter writer, string id, string name, string source)
    {
        writer.WriteStartObject();
        writer.WriteString("id", id);
        writer.WriteString("name", name);
        writer.WriteString("source", source);
        writer.WriteEndObject();
    }
}
