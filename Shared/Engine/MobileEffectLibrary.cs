using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Export.Presets;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class MobileEffectLibrary : IDisposable
{
    private readonly EffectLibraryRepository repository;
    private readonly EffectLibraryTransferService transfer;
    private PreparedEffectLibraryImport? prepared;

    internal MobileEffectLibrary(string directory)
    {
        repository = new(directory);
        var fonts = new MobileLibraryFonts();
        transfer = new(repository, fonts, fonts);
    }

    internal byte[] State() => EngineSnapshot.EffectLibrary(ReadSnapshot());

    internal byte[] PrepareImport(JsonElement request)
    {
        var paths = request.GetProperty("paths").EnumerateArray().Select(value =>
            value.GetString() ?? throw new InvalidDataException("导入文件路径无效。")).ToImmutableArray();
        if (paths.IsEmpty || paths.Any(path => !Path.IsPathFullyQualified(path)))
        {
            throw new InvalidDataException("请选择要导入资源库的文件。");
        }

        var preview = Analyze(paths);
        prepared = preview;
        return EngineSnapshot.Write(writer => WritePreview(writer, preview));
    }

    internal byte[] CommitImport(JsonElement request)
    {
        var id = request.RequiredId("id");
        if (prepared is not { } current || current.Id != id)
        {
            throw new InvalidDataException("导入预览已失效，请重新选择文件。");
        }

        var decisions = new Dictionary<int, EffectLibraryImportDecision>();
        var choices = request.Field("decisions");
        if (choices.ValueKind != JsonValueKind.Undefined)
        {
            if (choices.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("导入预览包含无效操作。");
            }
            foreach (var choice in choices.EnumerateObject())
            {
                if (!int.TryParse(choice.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                    !decisions.TryAdd(index, choice.Value.GetString() switch
                    {
                        "import" => EffectLibraryImportDecision.IMPORT,
                        "replace" => EffectLibraryImportDecision.REPLACE,
                        "mergeProfile" => EffectLibraryImportDecision.MERGE_PROFILE,
                        "asNewVersion" => EffectLibraryImportDecision.AS_NEW_VERSION,
                        "skip" => EffectLibraryImportDecision.SKIP,
                        _ => throw new InvalidDataException("导入预览包含无效操作。")
                    }))
                {
                    throw new InvalidDataException("导入预览包含无效行号。");
                }
            }
        }

        try
        {
            transfer.CommitImportAsync(current.Plan, decisions).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException) when (repository.Snapshot.Revision != current.Plan.ExpectedRevision)
        {
            var refreshed = Analyze(current.Paths);
            prepared = refreshed;
            return EngineSnapshot.Write(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("status", "stale");
                writer.WritePropertyName("preview");
                WritePreview(writer, refreshed);
                writer.WriteEndObject();
            });
        }

        prepared = null;
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("status", "committed");
            writer.WritePropertyName("library");
            EngineSnapshot.WriteEffectLibrary(writer, repository.Snapshot);
            writer.WriteEndObject();
        });
    }

    internal byte[] DiscardImport(JsonElement request)
    {
        if (request.OptionalId("id") is not { } id || prepared?.Id == id)
        {
            prepared = null;
        }
        return "{}"u8.ToArray();
    }

    internal byte[] Export(JsonElement request)
    {
        var snapshot = ReadSnapshot();
        if (request.OptionalId("revision") is { } revision && revision != snapshot.Revision)
        {
            throw new InvalidOperationException("资源库已更新，请刷新后重新确认导出。");
        }

        var styleIds = Selection(request, "styleIds");
        var effectIds = Selection(request, "effectIds");
        var presetIds = Selection(request, "exportPresetIds");
        var presets = snapshot.ExportPresets.Presets.Where(preset => presetIds.Contains(preset.Id)).ToImmutableArray();
        var styles = snapshot.Styles.Presets.Where(preset => styleIds.Contains(preset.Id)).ToImmutableArray();
        var effects = snapshot.Effects.Presets.Where(preset => effectIds.Contains(preset.Id)).ToImmutableArray();
        if (styles.Length != styleIds.Count || effects.Length != effectIds.Count || presets.Length != presetIds.Count ||
            styles.IsEmpty && effects.IsEmpty && presets.IsEmpty)
        {
            throw new InvalidDataException("请选择仍存在于个人资源库的导出项。");
        }

        var path = request.RequiredString("path");
        if (Path.IsPathFullyQualified(path) && Path.GetExtension(path).Equals(".aegiexports", StringComparison.OrdinalIgnoreCase)
            && styles.IsEmpty && effects.IsEmpty)
        {
            VideoExportPresetStore.SaveAsync(new() { Presets = presets }, path).GetAwaiter().GetResult();
            return "{}"u8.ToArray();
        }
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), ".aegilibrary", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("资源库包必须以 .aegilibrary 保存。");
        }

        transfer.ExportPackageAsync(styles, effects, path, includeFonts: !styles.IsEmpty && request.OptionalBool("includeFonts") != false,
                exportPresets: presets)
            .GetAwaiter().GetResult();
        return "{}"u8.ToArray();
    }

    internal byte[] SaveStyle(JsonElement request)
    {
        var id = request.OptionalId("presetId");
        var name = request.RequiredString("name").Trim();
        var patch = request.Field("style");
        repository.UpdateStylesAsync(current =>
        {
            var previous = FindStyle(current, id);
            var style = EngineStyle.Apply(previous?.Style ?? new(), patch);
            var next = previous is null ? new SubtitleStylePreset(Guid.NewGuid(), name, style) : previous with { Name = name, Style = style };
            var presets = previous is null ? current.Presets.Add(next) : current.Presets.Replace(previous, next);
            return current with { Presets = presets };
        }).GetAwaiter().GetResult();
        return EngineSnapshot.EffectLibrary(repository.Snapshot);
    }

    internal static SubtitleStylePreset? FindStyle(SubtitleStylePresetCollection styles, Guid? id)
    {
        return id is { } target ? styles.Presets.FirstOrDefault(preset => preset.Id == target)
            ?? throw new InvalidDataException("个人样式已不存在。") : null;
    }

    internal byte[] SaveEffect(JsonElement request)
    {
        var copy = request.OptionalBool("copy") == true;
        var existingId = request.OptionalId("presetId");
        var id = !copy && existingId.HasValue ? existingId.Value : Guid.NewGuid();
        var source = request.RequiredString("source");
        var name = request.RequiredString("name").Trim();
        var next = new EffectScriptPreset(id, name, copy ? EngineSession.CopyEffectSource(source, id) : source);
        repository.UpdateEffectsAsync(current =>
        {
            if (copy || !existingId.HasValue)
            {
                return current with { Presets = current.Presets.Add(next) };
            }
            var previous = current.Presets.FirstOrDefault(item => item.Id == id)
                ?? throw new InvalidDataException("个人特效已不存在。");
            return current with { Presets = current.Presets.Replace(previous, next) };
        }).GetAwaiter().GetResult();
        return EngineSnapshot.EffectLibrary(repository.Snapshot);
    }

    internal byte[] Delete(JsonElement request)
    {
        var id = request.RequiredId("presetId");
        switch (request.RequiredString("itemKind"))
        {
            case "style":
                using (var styles = new SubtitleStylePresetLibrary(repository))
                {
                    styles.RemoveAsync(id).GetAwaiter().GetResult();
                }
                break;
            case "effect":
                using (var effects = new EffectScriptPresetLibrary(repository))
                {
                    effects.RemoveAsync(id).GetAwaiter().GetResult();
                }
                break;
            default:
                throw new InvalidDataException("无法识别资源类型。");
        }
        return EngineSnapshot.EffectLibrary(repository.Snapshot);
    }

    public void Dispose() => repository.Dispose();

    internal EffectLibrarySnapshot ReadSnapshot()
    {
        repository.RefreshAsync().GetAwaiter().GetResult();
        return repository.Snapshot;
    }

    private PreparedEffectLibraryImport Analyze(ImmutableArray<string> paths)
    {
#if AEGINEXT_SHARED_RENDERER
        using var sizes = paths.Any(path => string.Equals(Path.GetExtension(path), ".ass", StringComparison.OrdinalIgnoreCase))
            ? SharedOverlayRenderer.CreateAssStyleSizeResolver(ReadSnapshot().FontFamilies) : null;
        var plan = transfer.AnalyzeImportAsync(paths, assFontSizeResolver: sizes).GetAwaiter().GetResult();
#else
        var plan = transfer.AnalyzeImportAsync(paths).GetAwaiter().GetResult();
#endif
        return new(Guid.NewGuid(), paths, plan);
    }

    private static HashSet<Guid> Selection(JsonElement request, string field)
    {
        var values = request.Field(field);
        return values.ValueKind == JsonValueKind.Undefined ? [] : values.EnumerateArray().Select(item => item.GetGuid()).ToHashSet();
    }

    private static void WritePreview(Utf8JsonWriter writer, PreparedEffectLibraryImport preview)
    {
        writer.WriteStartObject();
        writer.WriteString("id", preview.Id);
        writer.WriteStartArray("rows");
        foreach (var row in preview.Plan.Rows)
        {
            writer.WriteStartObject();
            writer.WriteNumber("index", row.Index);
            writer.WriteString("kind", row.Kind.ToString().ToLowerInvariant());
            writer.WriteString("status", row.Status.ToString().ToLowerInvariant());
            writer.WriteString("name", row.Name);
            writer.WriteString("sourceName", row.SourceName);
            writer.WriteBoolean("canImport", row.CanImport);
            writer.WriteBoolean("canReplace", row.CanReplace);
            writer.WriteBoolean("canMergeProfile", row.CanMergeProfile);
            writer.WriteBoolean("canImportAsNewVersion", row.CanImportAsNewVersion);
            writer.WriteNumber("voiceSampleCount", row.VoiceSampleCount);
            writer.WriteNumber("voiceModelCount", row.VoiceModelCount);
            writer.WriteBoolean("includesFonts", row.IncludesFonts);
            writer.WriteString("decision", row.Status == EffectLibraryImportStatus.NEW && !row.ConflictGroupId.HasValue ? "import" : "skip");
            writer.WriteString("conflictReason", row.ConflictReason.ToString().ToLowerInvariant());
            if (row.TargetId is { } target)
            {
                writer.WriteString("targetId", target);
            }
            writer.WriteString("dslId", row.DslId);
            writer.WriteString("previousDslId", row.PreviousDslId);
            if (row.ConflictGroupId is { } group)
            {
                writer.WriteNumber("conflictGroupId", group);
            }
            writer.WriteStartArray("conflictingNames");
            foreach (var name in row.ConflictingNames)
            {
                writer.WriteStringValue(name);
            }
            writer.WriteEndArray();
            writer.WriteStartArray("diagnostics");
            foreach (var diagnostic in row.Diagnostics)
            {
                writer.WriteStartObject();
                writer.WriteString("code", diagnostic.Code);
                writer.WriteString("message", diagnostic.Message);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
