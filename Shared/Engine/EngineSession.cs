using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession : IDisposable
{
    private static readonly JsonDocumentOptions requestOptions = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };

    private ProjectEditor editor = new();
    private PreparedProjectScene? preparedScene;
    private string? libraryDirectory;
    private MobileEffectLibrary? mobileEffectLibrary;
#if AEGINEXT_SHARED_RENDERER
    private readonly Func<IDisposable>? beginRenderScope;
    private SharedOverlayWorker? sharedRenderer;
    private ProjectDocument? rendererSource;
    private ProjectDocument? rendererDocument;
    private ImmutableArray<Guid> rendererTrackIds;
    private Guid rendererFontRevision;
    private EffectLibrarySnapshot rendererLibrary = new();
    internal const bool HasSharedRenderer = true;
#else
    internal const bool HasSharedRenderer = false;
#endif

    internal EngineSession(Func<IDisposable>? beginRenderScope)
    {
#if AEGINEXT_SHARED_RENDERER
        this.beginRenderScope = beginRenderScope;
#endif
    }

    internal byte[] Open(ReadOnlySpan<byte> bytes)
    {
        var loaded = new ProjectEditor(ProjectStore.Deserialize(bytes));
        var state = EngineSnapshot.State(loaded, ReadLibrary());
        DiscardResourceEdit();
        editor = loaded;
        subtitleProjections.Clear();
        workspaceStateMigrated = false;
        preparedScene = null;
        return state;
    }

    internal byte[] Save() => ProjectStore.Serialize(WithoutMigratedWorkspaceState(editor.Snapshot));

    public void Dispose()
    {
        DiscardResourceEdit();
        mobileEffectLibrary?.Dispose();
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
        var kind = request.OptionalString("kind");
        switch (kind)
        {
            case "effectScriptPreview":
                return RenderEffectScriptPreview(request);
            case "libraryStylePreview":
                return RenderLibraryStylePreview(request);
        }

        var time = request.RequiredTime("time");
        var trackIds = ExportTrackIds(request);
        var directory = request.OptionalString("projectDirectory");
        if (directory is not null && !Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException("Project asset directory must be absolute.");
        }

        var source = editor.Snapshot;
        if (!ReferenceEquals(source, rendererSource) || rendererTrackIds.IsDefault != trackIds.IsDefault ||
            !trackIds.IsDefault && !rendererTrackIds.SequenceEqual(trackIds))
        {
            rendererDocument = ExportDocument(request);
            rendererSource = source;
            rendererTrackIds = trackIds;
        }

        var worker = sharedRenderer ??= new(beginRenderScope);
        if (kind == "burnInOverlay")
        {
            var outputWidth = request.RequiredInt("outputWidth");
            var outputHeight = request.RequiredInt("outputHeight");
            return worker.Use(renderer => renderer.RenderBurnInOverlay(rendererDocument!, time, directory,
                rendererLibrary.FontFamilies, rendererFontRevision, outputWidth, outputHeight));
        }

        var previewWidth = request.OptionalInt("previewWidth");
        var previewHeight = request.OptionalInt("previewHeight");
        if (previewWidth.HasValue != previewHeight.HasValue)
        {
            throw new InvalidDataException("Preview rendering requires both pixel dimensions.");
        }
        (int Width, int Height)? previewSize = previewWidth is { } width && previewHeight is { } height ? (width, height) : null;
        return worker.Render(rendererDocument!, time, directory, rendererLibrary.FontFamilies, rendererFontRevision, previewSize);
#else
        throw new PlatformNotSupportedException("The shared AegiNext renderer is not included in this build.");
#endif
    }

    internal byte[] Query(ReadOnlySpan<byte> bytes)
    {
        using var json = JsonDocument.Parse(bytes.ToArray(), requestOptions);
        var request = json.RootElement;
        var kind = request.RequiredString("kind");
        byte[]? result = null;
        HandleSceneQuery(request, kind, ref result);
        if (result is not null)
        {
            return result;
        }

        return kind switch
        {
            "state" => State(request),
            "frame" => Frame(request),
            "previewSubtitleDraft" => PreviewSubtitleDraft(request),
            "subtitleInsertionPreset" => SubtitleInsertionPreset(request),
            "freezeExport" => FreezeExport(request),
            "prepareProjectMerge" or "prepareImageImport" or "prepareImageRelink" => PrepareResourceEdit(kind, request),
            "prepareSubtitleImport" => PrepareSubtitleImport(request),
            "prepareSubtitleExport" => PrepareSubtitleExport(request),
            "voices" => MobileLibrary(request).Voices(request),
            "videoPresets" => MobileLibrary(request).VideoPresets(request),
            "effectLibrary" => MobileLibrary(request).State(),
            "libraryStylePreview" => LibraryStylePreviewFrame(request),
            "prepareEffectLibraryImport" => MobileLibrary(request).PrepareImport(request),
            "analyzeEffectScript" => AnalyzeEffectScript(request),
            "prepareEffectScriptPreview" => PrepareEffectScriptPreview(request),
            "effectScriptPreviewFrame" => EffectScriptPreviewFrame(request),
            "readProjectWorkspaceState" => ReadProjectWorkspaceState(request),
            "inspectSettings" => MobileSettingsPackage.Inspect(request.RequiredString("path")),
            "writeSettings" => MobileSettingsPackage.Write(request.RequiredString("path"), request.RequiredString("target"),
                request.Field("preferences"), request.Field("exportPresets"), request.OptionalBool("portableWorkspace") == true),
            _ => throw new InvalidDataException("Unknown engine query.")
        };
    }

    internal byte[] Command(ReadOnlySpan<byte> bytes)
    {
        using var json = JsonDocument.Parse(bytes.ToArray(), requestOptions);
        var request = json.RootElement;
        var kind = request.RequiredString("kind");
        SetLibraryDirectory(request);
        subtitleProjections.Clear();
        switch (kind)
        {
            case "writeProjectWorkspaceState":
                return WriteProjectWorkspaceState(request);
            case "markProjectWorkspaceStateMigrated":
                return MarkProjectWorkspaceStateMigrated(request);
            case "voiceLibrary":
                return MobileLibrary(request).EditVoice(request);
            case "commitEffectLibraryImport":
                return MobileLibrary(request).CommitImport(request);
            case "discardEffectLibraryImport":
                return MobileLibrary(request).DiscardImport(request);
            case "exportEffectLibrary":
                return MobileLibrary(request).Export(request);
            case "saveLibraryStyle":
                return MobileLibrary(request).SaveStyle(request);
            case "saveLibraryEffect":
                return MobileLibrary(request).SaveEffect(request);
            case "deleteLibraryPreset":
                return MobileLibrary(request).Delete(request);
            case "saveProject":
                SaveProjectAt(request);
                break;
            case "editAssetLibrary":
                EditAssetLibrary(request);
                break;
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
            case "updateLayerTiming":
                return State(request, clipEditRejected: !TryUpdateLayerTiming(request));
            case "appendTrack":
                editor.AddTrack(request.RequiredString("name"));
                break;
            case "applyKoumoriTiming":
                ApplyKoumoriTiming(request);
                break;
            case "renameTrack":
                editor.RenameTrack(request.RequiredId("trackId"), request.RequiredString("name"));
                break;
            case "copyClips":
                return CopyMobileClips(request);
            case "pasteClips":
                return PasteMobileClips(request);
            case "appendCue":
                return State(request, clipEditRejected: !TryAppendCue(request));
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
                    var copy = request.OptionalBool("copy") == true;
                    var id = copy ? Guid.NewGuid() : request.OptionalId("presetId") ?? Guid.NewGuid();
                    var source = request.RequiredString("source");
                    var effectPreset = new EffectScriptPreset(id, request.RequiredString("name"),
                        copy ? CopyEffectSource(source, id) : source);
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
                editor.ImportSubtitleLines(ParseAss(request, request.RequiredString("text"), editor.Snapshot),
                    request.OptionalString("name") ?? "ASS");
                break;
            case "importSrt":
                editor.ImportSubtitleLines(SubtitleTextFormat.ParseSrt(request.RequiredString("text")),
                    request.OptionalString("name") ?? "SRT");
                break;
            case "readPreparedSubtitleImport":
                return ReadPreparedSubtitleImport(request.RequiredId("id"));
            case "commitSubtitleImport":
                var importLibrary = ReadLibrary();
                CommitSubtitleImport(request);
                return EngineSnapshot.State(editor, importLibrary);
            case "exportAss":
                return Encoding.UTF8.GetBytes(ConvertSubtitles(request, "ass").Text);
            case "exportSrt":
                return Encoding.UTF8.GetBytes(ConvertSubtitles(request, "srt").Text);
            default:
                var handled = false;
                HandleSubtitleCommand(request, kind, ref handled);
                if (!handled)
                {
                    HandleTimelineCommand(request, kind, ref handled);
                }
                if (!handled)
                {
                    HandleSceneCommand(request, kind, ref handled);
                }
                if (!handled)
                {
                    throw new InvalidDataException("Unknown engine command.");
                }
                break;
        }

        return State(request);
    }

    partial void HandleSubtitleCommand(JsonElement request, string kind, ref bool handled);

    partial void HandleTimelineCommand(JsonElement request, string kind, ref bool handled);

    partial void HandleSceneCommand(JsonElement request, string kind, ref bool handled);

    partial void HandleSceneQuery(JsonElement request, string kind, ref byte[]? result);

    private ProjectDocument ExportDocument(JsonElement request)
    {
        var document = editor.Snapshot;
        var trackIds = ExportTrackIds(request);
        if (trackIds.IsDefault)
        {
            return document;
        }

        var ids = trackIds.ToHashSet();
        var tracks = document.Tracks.Where(value => ids.Contains(value.Id)).ToImmutableArray();
        if (tracks.Length != ids.Count)
        {
            throw new InvalidDataException("An export track was not found.");
        }
        var layers = document.Layers.Where(layer => ids.Contains(layer.TrackId)).ToImmutableArray();
        var subtitleIds = layers.Select(layer => layer.SubtitleId).OfType<Guid>().ToHashSet();
        return document with
        {
            Tracks = tracks,
            Layers = layers,
            Subtitles = document.Subtitles.Where(cue => subtitleIds.Contains(cue.Id)).ToImmutableArray()
        };
    }

    private static ImmutableArray<Guid> ExportTrackIds(JsonElement request)
    {
        if (request.Field("ids") is { ValueKind: JsonValueKind.Array } selected)
        {
            return selected.EnumerateArray().Select(value => value.GetGuid()).Distinct().Order().ToImmutableArray();
        }
        return request.OptionalId("trackId") is { } single ? [single] : default;
    }

    private byte[] State(JsonElement request, bool clipEditRejected = false)
    {
        SetLibraryDirectory(request);
        return EngineSnapshot.State(editor, ReadLibrary(), clipEditRejected: clipEditRejected);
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
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!string.Equals(directory, libraryDirectory, StringComparison.Ordinal))
            {
                mobileEffectLibrary?.Dispose();
                mobileEffectLibrary = null;
                libraryDirectory = directory;
            }
        }
    }

    private MobileEffectLibrary MobileLibrary(JsonElement request)
    {
        SetLibraryDirectory(request);
        return mobileEffectLibrary ??= new(libraryDirectory ?? throw new InvalidOperationException("No effect-library directory has been selected."));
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
            editor.Apply("Edit subtitle text", document =>
                ProjectEditingOperations.ReplaceSubtitleTextRange(document, id, index, length, text, InsertionStyle(request)));
            return;
        }

        editor.Apply("Edit subtitle text", document => ApplySubtitleDraft(document, id, text, request));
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
            var text = reader.ReadToEnd();
#if AEGINEXT_SHARED_RENDERER
            var styles = SharedOverlayRenderer.ImportAssStyles(text, ReadLibrary().FontFamilies);
#else
            var styles = AssSubtitleFormat.ParseStyles(text);
#endif
            var imported = styles.Styles.Select(style => new SubtitleStylePreset(Guid.NewGuid(), style.Name, style.Style)).ToArray();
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

    internal static string CopyEffectSource(string source, Guid id)
    {
        var script = EffectScriptParser.Parse(source);
        var header = Regex.Match(source, @"^[^\S\r\n]*\uFEFF?[^\S\r\n]*effect[^\S\r\n]+""(?<id>[a-z][a-z0-9.-]{0,63})""",
            RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        var identifier = header.Groups["id"];
        if (!identifier.Success || identifier.Value != script.Id)
        {
            throw new InvalidDataException("找不到特效脚本标识。");
        }
        return string.Concat(source.AsSpan(0, identifier.Index), $"copy-{id:N}",
            source.AsSpan(identifier.Index + identifier.Length));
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
