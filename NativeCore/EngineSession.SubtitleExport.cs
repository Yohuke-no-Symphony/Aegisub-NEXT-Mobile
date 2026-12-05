using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.SubtitleFormats;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private byte[] PrepareSubtitleExport(JsonElement request)
    {
        var result = ConvertSubtitles(request, request.RequiredString("format"));
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("text", result.Text);
            WriteSubtitleDiagnostics(writer, result.Diagnostics);
            writer.WriteEndObject();
        });
    }

    private SubtitleFormatWriteResult ConvertSubtitles(JsonElement request, string format)
    {
        var document = ExportDocument(request);
        var mapping = SubtitleTimelineExchange.GetMapping(document.Media);
        var offset = mapping?.Origin ?? MediaTime.Zero;
        SubtitleFormatWriteResult result;
        switch (format)
        {
            case "ass":
#if AEGINEXT_SHARED_RENDERER
                SetLibraryDirectory(request);
                result = SharedOverlayRenderer.ExportAss(document, offset, request.OptionalString("projectDirectory"),
                    ReadLibrary().FontFamilies);
#else
                result = AssSubtitleFormat.Write(document, offset);
#endif
                break;
            case "srt":
                result = new(SubtitleTextFormat.WriteSrt(document.Subtitles, offset), SubtitleFormatLossAnalysis.ForSrt(document));
                break;
            case "lrc":
            case "enhancedLrc":
                result = LrcSubtitleFormat.Write(document, offset, enhanced: format == "enhancedLrc");
                break;
            default:
                throw new InvalidDataException("不支持的字幕导出格式。");
        }
        return mapping.HasValue ? result : result with
        {
            Diagnostics = result.Diagnostics.Add(new("Subtitle.PlaybackOriginUnknown", "关联媒体的播放零点未知，导出使用工程绝对时间。"))
        };
    }

    private static void WriteSubtitleDiagnostics(Utf8JsonWriter writer, ImmutableArray<SubtitleFormatDiagnostic> diagnostics)
    {
        writer.WriteStartArray("diagnostics");
        foreach (var diagnostic in diagnostics)
        {
            writer.WriteStartObject();
            writer.WriteString("code", diagnostic.Code);
            writer.WriteString("message", diagnostic.Message);
            if (diagnostic.SubtitleId is { } subtitleId)
            {
                writer.WriteString("subtitleId", subtitleId);
            }
            if (diagnostic.LayerId is { } layerId)
            {
                writer.WriteString("layerId", layerId);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
