using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal static partial class EngineSnapshot
{
    private static void WriteAssetLibrary(Utf8JsonWriter writer, ProjectDocument document)
    {
        var uses = document.Layers.Where(layer => layer.Image is not null)
            .CountBy(layer => layer.Image!.AssetId).ToDictionary();
        writer.WriteStartObject("assetLibrary");
        writer.WriteBoolean("copy", document.AssetLibrary.AutoCopyToSources);
        writer.WriteStartArray("folders");
        foreach (var folder in document.AssetLibrary.Folders)
        {
            writer.WriteStartObject();
            writer.WriteString("id", folder.Id);
            writer.WriteString("name", folder.Name);
            if (folder.ParentId is { } parent)
            {
                writer.WriteString("parent", parent);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("images");
        foreach (var asset in document.Assets.Where(asset => asset.Kind == ProjectAssetKind.IMAGE))
        {
            writer.WriteStartObject();
            writer.WriteString("id", asset.Id);
            writer.WriteBoolean("linked", asset.Storage == ProjectAssetStorage.LINKED);
            writer.WriteString("relativePath", asset.RelativePath);
            writer.WriteString("externalPath", asset.ExternalPath);
            writer.WriteNumber("uses", uses.GetValueOrDefault(asset.Id));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("items");
        foreach (var item in document.AssetLibrary.Items)
        {
            writer.WriteStartObject();
            writer.WriteString("id", item.Id);
            writer.WriteString("asset", item.AssetId);
            writer.WriteString("name", item.Name);
            if (item.FolderId is { } folder)
            {
                writer.WriteString("parent", folder);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
