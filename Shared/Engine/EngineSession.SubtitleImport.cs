using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private const int MAXIMUM_SUBTITLE_IMPORT_BYTES = 16 * 1024 * 1024;
    private PreparedSubtitleImport? preparedSubtitleImport;

    private AssImportResult ParseAss(JsonElement request, string text, ProjectDocument source)
    {
#if AEGINEXT_SHARED_RENDERER
        SetLibraryDirectory(request);
        return SharedOverlayRenderer.ImportAss(text, source.Width, source.Height,
            request.OptionalString("projectDirectory"), ReadLibrary().FontFamilies);
#else
        return AssSubtitleFormat.Parse(text, source.Width, source.Height);
#endif
    }

    private byte[] PrepareSubtitleImport(JsonElement request)
    {
        preparedSubtitleImport = null;
        var text = request.RequiredString("text");
        if (Encoding.UTF8.GetByteCount(text) > MAXIMUM_SUBTITLE_IMPORT_BYTES)
        {
            throw new InvalidDataException("字幕文件超过 16 MiB。");
        }
        if (text.StartsWith('\uFEFF'))
        {
            text = text[1..];
        }
        var name = request.RequiredString("name");
        var format = request.RequiredString("format");
        var source = editor.Snapshot;
        var mapping = SubtitleTimelineExchange.GetMapping(source.Media);
        ImmutableArray<SubtitleFormatDiagnostic> diagnostics = mapping.HasValue ? [] :
            [new("Subtitle.PlaybackOriginUnknown", "关联媒体的播放零点未知，导入保留文件中的绝对时间。")];
        ProjectDocument result;
        if (format == "ass")
        {
            var imported = ParseAss(request, text, source);
            diagnostics = diagnostics.AddRange(imported.Diagnostics);
            result = ProjectEditingOperations.ImportSubtitleLines(source, SubtitleTimelineExchange.ToProjectTime(imported, mapping ?? default), name);
        }
        else if (format is "srt" or "lrc")
        {
            ImmutableArray<SubtitleLine> lines;
            if (format == "lrc")
            {
                var imported = LrcSubtitleFormat.Parse(text);
                lines = imported.Lines;
                diagnostics = diagnostics.AddRange(imported.Diagnostics);
            }
            else
            {
                lines = SubtitleTextFormat.ParseSrt(text);
            }
            lines = SubtitleTimelineExchange.ToProjectTime(lines, mapping ?? default);
            var trackId = request.OptionalId("trackId");
            var track = source.Tracks.FirstOrDefault(item => item.Id == trackId);
            if (track is { AutoApplyStyle: true, DefaultStyle: { } style })
            {
                lines = lines.Select(line => line with
                {
                    Style = style, StyleName = track.StylePresetName ?? line.StyleName, StylePresetId = track.StylePresetId
                }).ToImmutableArray();
            }
            result = ProjectEditingOperations.ImportSubtitleLines(source, lines, name);
        }
        else
        {
            throw new InvalidDataException("只支持导入 ASS、SRT 和 LRC 字幕文件。");
        }

        var newTracks = result.Tracks.Take(result.Tracks.Length - source.Tracks.Length).ToImmutableArray();
        if (newTracks.IsEmpty)
        {
            throw new InvalidDataException("文件中没有可导入的字幕或图形。");
        }
        var addedLayers = result.Layers.Skip(source.Layers.Length).ToImmutableArray();
        var samples = result.Subtitles.Skip(source.Subtitles.Length).Take(8).ToImmutableArray();
        var plan = new PreparedSubtitleImport(Guid.NewGuid(), result);
        var fingerprint = ProjectStore.ComputeFingerprint(source);
        var preview = EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("id", plan.Id);
            writer.WriteString("fingerprint", fingerprint);
            writer.WriteNumber("subtitleCount", result.Subtitles.Length - source.Subtitles.Length);
            writer.WriteNumber("graphicCount", addedLayers.Count(layer => layer.Kind == LayerKind.SHAPE));
            writer.WriteString("firstLayerId", addedLayers[0].Id);
            writer.WriteStartArray("tracks");
            foreach (var track in newTracks)
            {
                writer.WriteStringValue(track.Name);
            }
            writer.WriteEndArray();
            writer.WriteStartArray("samples");
            foreach (var sample in samples)
            {
                writer.WriteStartObject();
                writer.WriteString("id", sample.Id);
                writer.WriteString("text", sample.Text);
                EngineSnapshot.WriteTime(writer, "start", sample.Start);
                EngineSnapshot.WriteTime(writer, "end", sample.End);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            WriteSubtitleDiagnostics(writer, diagnostics);
            writer.WriteEndObject();
        });
        preparedSubtitleImport = plan;
        return preview;
    }

    private byte[] ReadPreparedSubtitleImport(Guid id)
    {
        var plan = preparedSubtitleImport;
        if (plan?.Id != id)
        {
            throw new InvalidOperationException("字幕导入预览已失效。");
        }
        return ProjectStore.Serialize(plan.Project);
    }

    private void CommitSubtitleImport(JsonElement request)
    {
        var fingerprint = request.RequiredString("fingerprint");
        var current = editor.Snapshot;
        if (!string.Equals(ProjectStore.ComputeFingerprint(current), fingerprint, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("工程内容已变化，请重新预览导入。");
        }
        var prepared = ProjectStore.Deserialize(request.GetProperty("project").GetBytesFromBase64());
        if (prepared.Id != current.Id)
        {
            throw new InvalidOperationException("字幕导入预览不属于当前工程。");
        }
        editor.Apply("Import subtitles", document => document with
        {
            Tracks = prepared.Tracks, Layers = prepared.Layers, Subtitles = prepared.Subtitles
        });
    }
}
