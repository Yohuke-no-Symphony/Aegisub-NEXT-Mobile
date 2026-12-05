using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Mobile.Engine;

internal sealed class EngineSession : IDisposable
{
    private static readonly JsonDocumentOptions requestOptions = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };

    private ProjectEditor editor = new();
    private PreparedProjectScene? preparedScene;
    private string? libraryDirectory;
#if AEGINEXT_SHARED_RENDERER
    private SharedOverlayWorker? sharedRenderer;
    private ProjectDocument? rendererSource;
    private ProjectDocument? rendererDocument;
    private Guid? rendererTrackId;
    private Guid rendererFontRevision;
    private EffectLibrarySnapshot rendererLibrary = new();
    internal const bool HasSharedRenderer = true;
#else
    internal const bool HasSharedRenderer = false;
#endif

    internal Lock Gate { get; } = new();

    internal byte[] Open(ReadOnlySpan<byte> bytes)
    {
        var loaded = new ProjectEditor(ProjectStore.Deserialize(bytes));
        var state = EngineSnapshot.State(loaded, ReadLibrary());
        editor = loaded;
        preparedScene = null;
        return state;
    }

    internal byte[] Save() => ProjectStore.Serialize(editor.Snapshot);

    public void Dispose()
    {
#if AEGINEXT_SHARED_RENDERER
        sharedRenderer?.Dispose();
        sharedRenderer = null;
#endif
    }

    internal byte[] Render(ReadOnlySpan<byte> bytes)
    {
#if AEGINEXT_SHARED_RENDERER
        using var json = JsonDocument.Parse(bytes.ToArray(), requestOptions);
        var request = json.RootElement;
        var time = request.RequiredTime("time");
        var trackId = request.OptionalId("trackId");
        var directory = request.OptionalString("projectDirectory");
        if (directory is not null && !Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException("Project asset directory must be absolute.");
        }

        var source = editor.Snapshot;
        if (!ReferenceEquals(source, rendererSource) || rendererTrackId != trackId)
        {
            rendererDocument = ExportDocument(request);
            rendererSource = source;
            rendererTrackId = trackId;
        }

        var worker = sharedRenderer ??= new();
        return worker.Render(rendererDocument!, time, directory, rendererLibrary.FontFamilies, rendererFontRevision);
#else
        throw new PlatformNotSupportedException("The shared AegiNext renderer is not included in this build.");
#endif
    }

    internal byte[] Query(ReadOnlySpan<byte> bytes)
    {
        using var json = JsonDocument.Parse(bytes.ToArray(), requestOptions);
        var request = json.RootElement;
        return request.RequiredString("kind") switch
        {
            "state" => State(request),
            "frame" => Frame(request),
            _ => throw new InvalidDataException("Unknown engine query.")
        };
    }

    internal byte[] Command(ReadOnlySpan<byte> bytes)
    {
        using var json = JsonDocument.Parse(bytes.ToArray(), requestOptions);
        var request = json.RootElement;
        var kind = request.RequiredString("kind");
        SetLibraryDirectory(request);
        switch (kind)
        {
            case "undo":
                editor.Undo();
                break;
            case "redo":
                editor.Redo();
                break;
            case "replaceText":
                ReplaceText(request);
                break;
            case "updateTiming":
                editor.SetSubtitleTiming(request.RequiredId("id"), request.RequiredTime("start"),
                    request.RequiredTime("end"), TimelineEditMode.CROP);
                break;
            case "appendTrack":
                editor.AddTrack(request.RequiredString("name"));
                break;
            case "renameTrack":
                editor.RenameTrack(request.RequiredId("trackId"), request.RequiredString("name"));
                break;
            case "appendCue":
                editor.AddSubtitle(request.RequiredTime("start"), request.RequiredTime("end"), request.RequiredString("text"),
                    request.OptionalId("trackId"));
                break;
            case "removeCue":
                editor.RemoveSubtitle(request.RequiredId("id"));
                break;
            case "bindMedia":
                BindMedia(request);
                break;
            case "applyStyle":
                ApplyStyle(request);
                break;
            case "applyInlineStyle":
                editor.ApplySubtitleInlineStyle(request.RequiredId("id"), request.RequiredInt("startIndex"),
                    request.RequiredInt("length"), EngineStyle.Inline(request.GetProperty("style")));
                break;
            case "clearInlineStyle":
                editor.ClearSubtitleInlineStyle(request.RequiredId("id"), request.RequiredInt("startIndex"), request.RequiredInt("length"));
                break;
            case "importStyles":
                ImportStyles(request.RequiredString("path"));
                break;
            case "saveStyle":
                SaveStyle(request);
                break;
            case "removeStyle":
                using (var repository = OpenLibrary())
                using (var library = new SubtitleStylePresetLibrary(repository))
                {
                    library.RemoveAsync(request.RequiredId("presetId")).GetAwaiter().GetResult();
                }
                break;
            case "applyEffect":
                ApplyEffect(request);
                break;
            case "updateEffect":
                UpdateEffect(request);
                break;
            case "removeEffect":
                editor.RemoveEffectInstance(request.RequiredId("layerId"), request.RequiredId("effectId"));
                break;
            case "saveEffect":
                using (var repository = OpenLibrary())
                using (var library = new EffectScriptPresetLibrary(repository))
                {
                    var effectPreset = new EffectScriptPreset(request.OptionalId("presetId") ?? Guid.NewGuid(),
                        request.RequiredString("name"), request.RequiredString("source"));
                    library.UpsertAsync(effectPreset).GetAwaiter().GetResult();
                }
                break;
            case "removeEffectPreset":
                using (var repository = OpenLibrary())
                using (var library = new EffectScriptPresetLibrary(repository))
                {
                    library.RemoveAsync(request.RequiredId("presetId")).GetAwaiter().GetResult();
                }
                break;
            case "importAss":
                editor.ImportSubtitleLines(AssSubtitleFormat.Parse(request.RequiredString("text"),
                    editor.Snapshot.Width, editor.Snapshot.Height), request.OptionalString("name") ?? "ASS");
                break;
            case "importSrt":
                editor.ImportSubtitleLines(SubtitleTextFormat.ParseSrt(request.RequiredString("text")),
                    request.OptionalString("name") ?? "SRT");
                break;
            case "exportAss":
                return Encoding.UTF8.GetBytes(AssSubtitleFormat.Write(ExportDocument(request)).Text);
            case "exportSrt":
                return Encoding.UTF8.GetBytes(SubtitleTextFormat.WriteSrt(ExportDocument(request).Subtitles));
            default:
                throw new InvalidDataException("Unknown engine command.");
        }

        return State(request);
    }

    private ProjectDocument ExportDocument(JsonElement request)
    {
        var document = editor.Snapshot;
        if (request.OptionalId("trackId") is not { } trackId)
        {
            return document;
        }

        var track = document.Tracks.FirstOrDefault(value => value.Id == trackId)
            ?? throw new InvalidDataException("The requested export track was not found.");
        var layers = document.Layers.Where(layer => layer.TrackId == trackId).ToImmutableArray();
        var subtitleIds = layers.Select(layer => layer.SubtitleId).OfType<Guid>().ToHashSet();
        return document with
        {
            Tracks = [track],
            Layers = layers,
            Subtitles = document.Subtitles.Where(cue => subtitleIds.Contains(cue.Id)).ToImmutableArray()
        };
    }

    private byte[] State(JsonElement request)
    {
        SetLibraryDirectory(request);
        return EngineSnapshot.State(editor, ReadLibrary());
    }

    private byte[] Frame(JsonElement request)
    {
        var document = editor.Snapshot;
        if (!ReferenceEquals(document, preparedScene?.Document))
        {
            preparedScene = new(document);
        }

        return EngineSnapshot.Frame(preparedScene!, request.RequiredTime("time"));
    }

    private void SetLibraryDirectory(JsonElement request)
    {
        if (request.OptionalString("directory") is { } path)
        {
            libraryDirectory = Path.GetFullPath(path);
        }
    }

    private EffectLibraryRepository OpenLibrary()
    {
        return new(libraryDirectory ?? throw new InvalidOperationException("No effect-library directory has been selected."));
    }

    private EffectLibrarySnapshot ReadLibrary()
    {
        if (libraryDirectory is null)
        {
            return new();
        }

        using var repository = OpenLibrary();
        repository.LoadAsync().GetAwaiter().GetResult();
        var snapshot = repository.Snapshot;
#if AEGINEXT_SHARED_RENDERER
        rendererLibrary = snapshot;
        rendererFontRevision = snapshot.Revision;
#endif
        return snapshot;
    }

    private void ReplaceText(JsonElement request)
    {
        var id = request.RequiredId("id");
        var text = request.RequiredString("text");
        if (request.OptionalInt("startIndex") is { } index && request.OptionalInt("length") is { } length)
        {
            editor.ReplaceSubtitleTextRange(id, index, length, text);
            return;
        }

        var existing = FindCue(id).Text;
        editor.ReplaceSubtitleTextRange(id, 0, existing.Length, text);
    }

    private void ApplyStyle(JsonElement request)
    {
        var line = FindCue(request.RequiredId("id"));
        if (request.OptionalId("presetId") is { } presetId)
        {
            var preset = ReadLibrary().Styles.Presets.FirstOrDefault(value => value.Id == presetId)
                ?? throw new InvalidDataException("The style preset was not found.");
            editor.UpdateSubtitle(line.Id, value => value with { Style = preset.Style, StyleName = preset.Name, StylePresetId = preset.Id });
            return;
        }

        editor.ApplySubtitleStyle(line.Id, EngineStyle.Apply(line.Style, request.GetProperty("style")));
    }

    private void SaveStyle(JsonElement request)
    {
        var baseStyle = request.OptionalId("id") is { } id ? FindCue(id).Style : new SubtitleStyle();
        var style = request.TryGetProperty("style", out var patch) ? EngineStyle.Apply(baseStyle, patch) : baseStyle;
        using var repository = OpenLibrary();
        using var library = new SubtitleStylePresetLibrary(repository);
        library.UpsertAsync(new SubtitleStylePreset(request.OptionalId("presetId") ?? Guid.NewGuid(), request.RequiredString("name"), style))
            .GetAwaiter().GetResult();
    }

    private void ImportStyles(string path)
    {
        using var repository = OpenLibrary();
        if (Path.GetExtension(path).Equals(".ass", StringComparison.OrdinalIgnoreCase))
        {
            using var source = File.OpenRead(path);
            if (source.Length > SubtitleStylePresetMetadataStore.MAXIMUM_FILE_BYTES)
            {
                throw new InvalidDataException("The ASS file is too large.");
            }

            using var reader = new StreamReader(source, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var imported = AssSubtitleFormat.ParseStyles(reader.ReadToEnd()).Styles
                .Select(style => new SubtitleStylePreset(Guid.NewGuid(), style.Name, style.Style)).ToArray();
            if (imported.Length == 0)
            {
                throw new InvalidDataException("The ASS file has no styles.");
            }

            repository.UpdateStylesAsync(current => current with { Presets = current.Presets.AddRange(imported) })
                .GetAwaiter().GetResult();
            return;
        }

        using var library = new SubtitleStylePresetLibrary(repository);
        library.ImportAsync(path).GetAwaiter().GetResult();
    }

    private void ApplyEffect(JsonElement request)
    {
        var layer = editor.Snapshot.Layers.First(value => value.Id == request.RequiredId("layerId"));
        string name;
        string source;
        if (request.OptionalString("presetId") is { } presetId)
        {
            if (presetId.StartsWith("builtin:", StringComparison.Ordinal))
            {
                var template = BuiltinEffectScripts.Get(presetId["builtin:".Length..]);
                name = template.Script.Id;
                source = template.Source;
            }
            else
            {
                var preset = ReadLibrary().Effects.Presets.FirstOrDefault(effect => effect.Id == Guid.Parse(presetId))
                    ?? throw new InvalidDataException("The effect preset was not found.");
                name = preset.Name;
                source = preset.Source;
            }
        }
        else
        {
            name = request.RequiredString("name");
            source = request.RequiredString("source");
        }

        if (!layer.Effects.Any(effect => effect.Source == source && effect.Name == name))
        {
            editor.AddEffectInstances(layer.Id, name, source, EngineParameters.Read(request, EffectScriptParser.Parse(source)));
        }
    }

    private void UpdateEffect(JsonElement request)
    {
        var layerId = request.RequiredId("layerId");
        var effectId = request.RequiredId("effectId");
        editor.UpdateEffectInstances([new(layerId, effectId)], effect => effect with
        {
            Parameters = UpdateParameters(request, effect),
            Start = request.OptionalTime("start") ?? effect.Start,
            End = request.OptionalTime("end") ?? effect.End,
            IsEnabled = request.OptionalBool("isEnabled") ?? effect.IsEnabled
        });
    }

    private static ImmutableDictionary<string, EffectScriptParameterValue> UpdateParameters(
        JsonElement request, EffectInstance effect)
    {
        var script = EffectScriptParser.Parse(effect.Source);
        return EngineParameters.Read(request, script) is { } parameters
            ? EffectScriptParameterBinder.Bind(script, effect.Parameters.SetItems(parameters))
            : effect.Parameters;
    }

    private void BindMedia(JsonElement request)
    {
        var path = Path.GetFullPath(request.RequiredString("path"));
        var projectPath = request.OptionalString("projectPath");
        var asset = projectPath is null
            ? File.Exists(path)
                ? new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, string.Empty, ExternalPath: path)
                : throw new FileNotFoundException("The media file is unavailable.", path)
            : ProjectResources.ImportAsync(path, ProjectAssetKind.MEDIA, Path.GetDirectoryName(Path.GetFullPath(projectPath))!)
                .GetAwaiter().GetResult();

        editor.Apply("Bind media", document =>
        {
            var previous = document.Media;
            var isAudioOnly = request.OptionalBool("audioOnly") ?? false;
            int? video = isAudioOnly ? null : request.OptionalInt("videoStreamIndex") ?? previous?.VideoStreamIndex ?? 0;
            var previousAudio = isAudioOnly == (previous?.VideoStreamIndex is null) ? previous?.AudioStreamIndex : null;
            int? audio = request.OptionalBool("hasAudio") is false
                ? null : request.OptionalInt("audioStreamIndex") ?? previousAudio ?? (isAudioOnly ? 0 : 1);
            if (previous is { } current)
            {
                asset = asset with { Id = current.AssetId };
            }

            return document with
            {
                Media = new(asset.Id, video, audio, previous?.MediaOrigin ?? default)
                {
                    PlaybackOrigin = previous?.PlaybackOrigin
                },
                Assets = previous is null ? document.Assets.Add(asset) :
                    document.Assets.Replace(document.Assets.First(value => value.Id == previous.AssetId), asset)
            };
        });
    }

    private SubtitleLine FindCue(Guid id) => editor.Snapshot.Subtitles.First(value => value.Id == id);
}
