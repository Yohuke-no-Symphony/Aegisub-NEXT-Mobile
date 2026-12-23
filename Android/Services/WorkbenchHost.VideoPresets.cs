using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private string MobileSettingsFile => Path.Combine(root, "mobile-settings.json");

    private void SaveMobileSettings(JsonObject local) =>
        DocumentStore.AtomicWrite(MobileSettingsFile, stream => stream.Write(EngineJson.Bytes(local)));

    private JsonObject VideoPresetQuery(string action, JsonObject? presets = null, string? id = null) =>
        Query(new() { ["kind"] = "videoPresets", ["action"] = action, ["exportPresets"] = presets, ["id"] = id });

    private void MigrateVideoPresets(JsonObject package, JsonObject local) =>
        PortableVideoPresets.Migrate(package, local, presets => VideoPresetQuery("migrate", presets));

    public JsonArray VideoPresets(JsonObject? librarySnapshot = null)
    {
        var presets = librarySnapshot == null ? VideoPresetQuery("list") : new JsonObject
        {
            ["presets"] = librarySnapshot["exportPresets"]?.DeepClone() ?? new JsonArray()
        };
        return PortableVideoPresets.Read(presets, ReadJson(MobileSettingsFile));
    }

    public void UpdateVideoPreset(string id, JsonObject? row)
    {
        var local = ReadJson(MobileSettingsFile);
        if (row == null)
        {
            VideoPresetQuery("delete", id: id);
            PortableVideoPresets.RemoveOverride(local, id);
        }
        else
        {
            var archive = PortableVideoPresets.Encode(row, VideoPresetQuery("list"), local);
            var updated = VideoPresetQuery("upsert", archive);
            PortableVideoPresets.SaveOverride(local, row, updated);
        }
        SaveMobileSettings(local);
    }
}
