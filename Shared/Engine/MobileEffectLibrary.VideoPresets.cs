using System.Text;
using System.Text.Json;
using AegiNext.Export.Presets;

namespace AegiNext.Mobile.Engine;

internal sealed partial class MobileEffectLibrary
{
    internal byte[] VideoPresets(JsonElement request)
    {
        using var presets = new VideoExportPresetLibrary(repository);
        var snapshot = ReadSnapshot();
        var action = request.RequiredString("action");
        switch (action)
        {
            case "list":
                break;
            case "delete":
                presets.RemoveAsync(request.RequiredId("id")).GetAwaiter().GetResult();
                break;
            case "migrate":
            case "upsert":
                var incoming = VideoExportPresetStore.Deserialize(
                    Encoding.UTF8.GetBytes(request.GetProperty("exportPresets").GetRawText()));
                if (action == "upsert")
                {
                    presets.UpsertAsync(incoming.Presets.Single()).GetAwaiter().GetResult();
                    break;
                }
                var rows = snapshot.ExportPresets.Presets.ToBuilder();
                var names = rows.Select(row => row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var ids = rows.Select(row => row.Id).ToHashSet();
                foreach (var row in incoming.Presets)
                {
                    // An existing library entry takes precedence on retries and after a desktop import.
                    if (!ids.Add(row.Id))
                    {
                        continue;
                    }
                    var name = row.Name;
                    for (var i = 2; !names.Add(name); i++)
                    {
                        var suffix = $" ({i})";
                        var length = Math.Min(row.Name.Length, VideoExportPresetValidator.MAX_NAME_LENGTH - suffix.Length);
                        if (char.IsHighSurrogate(row.Name[length - 1]))
                        {
                            length--;
                        }
                        name = row.Name[..length] + suffix;
                    }
                    rows.Add(row with { Name = name });
                }
                if (rows.Count != snapshot.ExportPresets.Presets.Length)
                {
                    repository.UpdateAsync(snapshot.Revision, current => current with
                    {
                        ExportPresets = new() { Presets = rows.ToImmutable() }
                    }).GetAwaiter().GetResult();
                }
                break;
            default:
                throw new InvalidDataException("Unsupported video preset operation.");
        }
        return VideoExportPresetStore.Serialize(presets.Snapshot);
    }
}
