using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
#if AEGINEXT_SHARED_RENDERER
using AegiNext.Rendering.Images;
using AegiNext.Rendering.Projects;
#endif

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private MobileResourceEdit? preparedResources;

    private void DiscardResourceEdit()
    {
        var resources = preparedResources;
        preparedResources = null;
        resources?.Dispose();
    }

    private byte[] PrepareResourceEdit(string kind, JsonElement request)
    {
        DiscardResourceEdit();
        var source = editor.Snapshot;
        var directory = Path.GetFullPath(request.RequiredString("projectDirectory"));
        var fingerprint = ProjectStore.ComputeFingerprint(source);
        preparedResources = kind == "prepareProjectMerge"
            ? PrepareMerge(source, directory, request, fingerprint)
            : PrepareImages(source, directory, request, fingerprint, kind == "prepareImageRelink");
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            if (preparedResources.SelectedLayer is { } selected)
            {
                writer.WriteString("selectedLayer", selected);
            }
            writer.WriteEndObject();
        });
    }

    internal byte[] CommitResourceEdit(EngineSession preparation)
    {
        var edit = preparation.preparedResources ?? throw new InvalidOperationException("没有已准备的工程资源。");
        preparation.preparedResources = null;
        using (edit)
        {
            if (edit.Fingerprint != ProjectStore.ComputeFingerprint(editor.Snapshot))
            {
                throw new InvalidOperationException("工程内容已变化，请重新选择素材或工程。");
            }
            var library = ReadLibrary();
            edit.Publish();
            editor.Apply(edit.Name, _ => edit.Document);
            edit.Accept();
            return EngineSnapshot.State(editor, library);
        }
    }

    private static MobileResourceEdit PrepareMerge(ProjectDocument target, string directory, JsonElement request, string fingerprint)
    {
        var sources = new List<ProjectMergeSource>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var targetPath = request.OptionalString("targetPath");
        foreach (var input in request.GetProperty("files").EnumerateArray())
        {
            var path = Path.GetFullPath(input.GetString() ?? throw new InvalidDataException("缺少来源工程。"));
            if (!paths.Add(path) || path == targetPath || ProjectBackupStore.IsBackupPath(path))
            {
                throw new InvalidDataException("不能合并当前工程、重复来源或备份文件。");
            }
            var document = ProjectStore.LoadAsync(path).GetAwaiter().GetResult();
            if (document.Width != target.Width || document.Height != target.Height || document.ReferenceWhiteNits != target.ReferenceWhiteNits)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} 的画布尺寸或参考白亮度与当前工程不同。");
            }
            var name = string.IsNullOrWhiteSpace(document.Name) ? Path.GetFileNameWithoutExtension(path) : document.Name;
            sources.Add(new(document, name, Path.GetDirectoryName(path)!));
        }
        if (sources.Count == 0)
        {
            throw new InvalidDataException("请选择要合并的工程。");
        }
        var resources = ProjectMergeResources.PrepareAsync(sources, directory).GetAwaiter().GetResult();
        try
        {
            var merged = ProjectEditingOperations.MergeProjects(target, resources.Sources);
            ProjectStore.ValidateSerialization(merged.Document);
            Guid? selected = merged.ImportedLayerIds.IsEmpty ? null : merged.ImportedLayerIds[0];
            return new(fingerprint, merged.Document, "Merge projects", selected, resources, resources.CommitAsync, resources.Accept);
        }
        catch
        {
            resources.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    private static MobileResourceEdit PrepareImages(ProjectDocument source, string directory, JsonElement request, string fingerprint, bool relink)
    {
        var files = request.GetProperty("files").EnumerateArray().Select(file => file.GetString() ?? throw new InvalidDataException("缺少图片文件。" )).ToArray();
        if (files.Length == 0 || relink && files.Length != 1)
        {
            throw new InvalidDataException("请选择要导入或重新授权的图片。");
        }
        var existing = relink ? source.Assets.Single(asset => asset.Id == request.RequiredId("assetId") && asset.Kind == ProjectAssetKind.IMAGE && asset.Storage == ProjectAssetStorage.LINKED) : null;
        var copy = !relink && (request.OptionalBool("copy") ?? source.AssetLibrary.AutoCopyToSources);
        var imports = files.Select(path => new ProjectImageImport(path, copy, existing?.Id, existing?.Sha256)).ToArray();
        var resources = ProjectImageResources.PrepareAsync(imports, directory, source.Assets).GetAwaiter().GetResult();
        try
        {
            var document = source;
            for (var index = 0; index < resources.Assets.Length; index++)
            {
                var candidate = resources.Assets[index];
                _ = ProbeImage(candidate, directory);
                if (existing is not null)
                {
                    document = document with { Assets = document.Assets.Replace(existing, candidate) };
                    continue;
                }
                var asset = document.Assets.FirstOrDefault(value => value.Kind == ProjectAssetKind.IMAGE && value.Storage == candidate.Storage &&
                    value.Sha256 == candidate.Sha256 && value.RelativePath == candidate.RelativePath && value.ExternalPath == candidate.ExternalPath);
                if (asset is null)
                {
                    asset = candidate;
                    document = document with { Assets = document.Assets.Add(asset) };
                }
                document = ProjectEditingOperations.AddAssetLibraryItem(document, new(Guid.NewGuid(), asset.Id,
                    Path.GetFileNameWithoutExtension(files[index]), request.OptionalId("folderId")));
            }
            ProjectStore.ValidateSerialization(document);
            return new(fingerprint, document, relink ? "Relink image" : "Import images", null, resources, resources.CommitAsync, resources.Accept);
        }
        catch
        {
            resources.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    private static (int Width, int Height, bool Animated) ProbeImage(ProjectAsset asset, string directory)
    {
#if AEGINEXT_SHARED_RENDERER
        using var stream = new DirectoryProjectAssetResolver(directory).Open(asset);
        var info = new SkiaImageDecoder().Probe(stream);
        return (info.Width, info.Height, info.IsAnimated);
#else
        throw new PlatformNotSupportedException("图片编辑需要共享渲染器。");
#endif
    }

    private void EditAssetLibrary(JsonElement request)
    {
        var action = request.RequiredString("action");
        var id = request.OptionalId("id");
        var parent = request.OptionalId("folderId");
        editor.Apply("Edit asset library", document => action switch
        {
            "setCopy" => ProjectEditingOperations.SetAssetAutoCopy(document, request.OptionalBool("copy") ?? true),
            "addFolder" => ProjectEditingOperations.AddAssetFolder(document, new(Guid.NewGuid(), request.RequiredString("name"), parent)),
            "renameFolder" => ProjectEditingOperations.RenameAssetFolder(document, id!.Value, request.RequiredString("name")),
            "moveFolder" => ProjectEditingOperations.MoveAssetFolder(document, id!.Value, parent),
            "deleteFolder" => ProjectEditingOperations.RemoveAssetFolder(document, id!.Value),
            "renameItem" => ProjectEditingOperations.RenameAssetLibraryItem(document, id!.Value, request.RequiredString("name")),
            "moveItem" => ProjectEditingOperations.MoveAssetLibraryItem(document, id!.Value, parent),
            "removeItem" => ProjectEditingOperations.RemoveUnusedAssetLibraryItems(document, [id!.Value]),
            "place" => PlaceImage(document, request),
            _ => throw new InvalidDataException("未知素材操作。")
        });
    }

    private static ProjectDocument PlaceImage(ProjectDocument document, JsonElement request)
    {
        var item = document.AssetLibrary.Items.Single(value => value.Id == request.RequiredId("id"));
        var asset = document.Assets.Single(value => value.Id == item.AssetId);
        var info = ProbeImage(asset, request.RequiredString("projectDirectory"));
        var ratio = Math.Min(1, Math.Min((double)document.Width / info.Width, (double)document.Height / info.Height));
        var width = info.Width * ratio;
        var height = info.Height * ratio;
        var start = request.RequiredTime("time");
        var layer = new ProjectLayer
        {
            Id = request.RequiredId("layerId"), Kind = LayerKind.IMAGE, Name = item.Name, Start = start, End = start + new MediaTime(3),
            Image = new(asset.Id, width, height) { Playback = info.Animated ? new() : null },
            Transform = new(X: (document.Width - width) / 2, Y: (document.Height - height) / 2)
        };
        return ProjectEditingOperations.CreateGraphicClip(document, layer, request.OptionalId("trackId")).Document;
    }
}
