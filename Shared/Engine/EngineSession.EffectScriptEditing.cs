using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private const int PREVIEW_CANVAS_WIDTH = 320;
    private const int PREVIEW_CANVAS_HEIGHT = 180;
    private const int PREVIEW_FRAME_RATE = 24;
    private const int MAXIMUM_PREVIEW_PIXELS = 1920 * 1080;
    private MobileEffectScriptPreview? effectScriptPreview;

    private static byte[] AnalyzeEffectScript(JsonElement request)
    {
        var source = request.RequiredString("source");
        var withinBudget = source.Length <= EffectScriptParser.MAXIMUM_SOURCE_CHARACTERS;
        var english = request.OptionalString("language") == "en";
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteStartArray("tokens");
            if (withinBudget && request.OptionalBool("includeTokens") != false)
            {
                foreach (var token in EffectScriptLanguage.Tokenize(source))
                {
                    if (token.Kind == EffectScriptSyntaxKind.TEXT)
                    {
                        continue;
                    }
                    writer.WriteStartObject();
                    writer.WriteNumber("start", token.Start);
                    writer.WriteNumber("length", token.Length);
                    writer.WriteString("kind", token.Kind.ToString().ToLowerInvariant());
                    writer.WriteEndObject();
                }
            }
            writer.WriteEndArray();

            writer.WriteStartArray("completions");
            if (withinBudget && request.OptionalInt("caret") is { } caret)
            {
                foreach (var candidate in EffectScriptLanguage.Complete(source, caret))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("start", candidate.Start);
                    writer.WriteNumber("length", candidate.Length);
                    writer.WriteString("insertion", candidate.Insertion);
                    writer.WriteString("label", candidate.Label);
                    writer.WriteString("hint", candidate.Hint.ToString().ToLowerInvariant());
                    writer.WriteString("hintText", MobileEffectScriptHints.Text(candidate.Hint, english));
                    writer.WriteEndObject();
                }
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    private byte[] PrepareEffectScriptPreview(JsonElement request)
    {
        effectScriptPreview = null;
        var parameters = ImmutableArray<EffectScriptParameter>.Empty;
        Exception? error = null;
        SetLibraryDirectory(request);
        try
        {
            var source = request.RequiredString("source");
            var script = EffectScriptParser.Parse(source);
            parameters = script.Parameters;
            var duration = request.RequiredTime("duration");
            if (duration < new MediaTime(1, 1000) || duration > new MediaTime(86400))
            {
                throw new InvalidDataException("预览时长须在 0.001 到 86400 秒之间。");
            }

            var library = libraryDirectory is null ? new EffectLibrarySnapshot() : MobileLibrary(request).ReadSnapshot();
            var style = request.OptionalId("styleId") is { } styleId
                ? library.Styles.Presets.FirstOrDefault(value => value.Id == styleId)?.Style
                    ?? throw new InvalidDataException("预览样式已不存在。")
                : EffectScriptPreviewSceneBuilder.DefaultStyle(PREVIEW_CANVAS_WIDTH, PREVIEW_CANVAS_HEIGHT);
            var overrides = ReadPreviewParameters(request, parameters);
            var document = EffectScriptPreviewSceneBuilder.Create(script.Id, source, request.RequiredString("text"), duration, style,
                PREVIEW_CANVAS_WIDTH, PREVIEW_CANVAS_HEIGHT, PREVIEW_FRAME_RATE, overrides);
            effectScriptPreview = new(document, library);
        }
        catch (Exception failure) when (failure is EffectScriptException or InvalidDataException or ArgumentException or OverflowException)
        {
            error = failure;
        }

        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            if (effectScriptPreview is { } preview)
            {
                writer.WriteString("id", preview.Id);
            }
            writer.WriteNumber("width", PREVIEW_CANVAS_WIDTH);
            writer.WriteNumber("height", PREVIEW_CANVAS_HEIGHT);
            writer.WriteStartArray("parameters");
            foreach (var parameter in parameters)
            {
                writer.WriteStartObject();
                writer.WriteString("name", parameter.Name);
                writer.WriteString("label", parameter.Label);
                writer.WriteString("kind", parameter.Kind.ToString().ToLowerInvariant());
                writer.WriteString("defaultValue", parameter.DefaultValue.ToSource());
                WriteParameterChoices(writer, "options", parameter.Options);
                WriteParameterChoices(writer, "suggestions", parameter.Suggestions);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (error is not null)
            {
                var diagnostic = error as EffectScriptException;
                writer.WriteStartObject("diagnostic");
                writer.WriteString("message", error.Message);
                writer.WriteNumber("line", diagnostic?.Line ?? 0);
                writer.WriteNumber("column", diagnostic?.Column ?? 1);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        });
    }

    private static ImmutableDictionary<string, EffectScriptParameterValue>? ReadPreviewParameters(JsonElement request,
        ImmutableArray<EffectScriptParameter> parameters)
    {
        var fields = request.Field("parameters");
        if (fields.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }
        if (fields.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("预览参数必须用名称指定。");
        }
        var values = ImmutableDictionary.CreateBuilder<string, EffectScriptParameterValue>(StringComparer.Ordinal);
        foreach (var parameter in parameters)
        {
            if (!fields.TryGetProperty(parameter.Name, out var field))
            {
                continue;
            }
            try
            {
                if (field.ValueKind != JsonValueKind.String)
                {
                    throw new EffectScriptException("请输入 DSL 参数值。");
                }
                values.Add(parameter.Name, EffectScriptParameterValue.Parse(field.GetString()!));
            }
            catch (EffectScriptException error)
            {
                throw new EffectScriptException($"参数 {parameter.Name}：{error.Message}", parameter.Line, parameter.Column, error);
            }
        }
        return values.ToImmutable();
    }

    private static void WriteParameterChoices(Utf8JsonWriter writer, string name, ImmutableArray<EffectScriptParameterChoice> choices)
    {
        writer.WriteStartArray(name);
        foreach (var choice in choices)
        {
            writer.WriteStartObject();
            writer.WriteString("label", choice.Label);
            writer.WriteString("value", choice.Value.ToSource());
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private MobileEffectScriptPreview RequireEffectScriptPreview(JsonElement request)
    {
        return effectScriptPreview is { } preview && preview.Id == request.RequiredId("id")
            ? preview : throw new InvalidOperationException("特效草稿预览已失效。");
    }

    private byte[] EffectScriptPreviewFrame(JsonElement request)
    {
        var preview = RequireEffectScriptPreview(request);
        return EngineSnapshot.Frame(preview.Scene, preview.Position(request.RequiredTime("time")));
    }

#if AEGINEXT_SHARED_RENDERER
    private byte[] RenderEffectScriptPreview(JsonElement request)
    {
        var preview = RequireEffectScriptPreview(request);
        var width = request.RequiredInt("previewWidth");
        var height = request.RequiredInt("previewHeight");
        if (width <= 0 || height <= 0 || (long)width * height > MAXIMUM_PREVIEW_PIXELS)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "特效草稿预览尺寸无效。");
        }
        var worker = sharedRenderer ??= new(beginRenderScope);
        return worker.Render(preview.Document, preview.Position(request.RequiredTime("time")), null,
            preview.Library.FontFamilies, preview.Library.Revision, (width, height));
    }
#endif
}
