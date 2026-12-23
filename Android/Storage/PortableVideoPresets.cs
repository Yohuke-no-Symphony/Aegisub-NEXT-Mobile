using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class PortableVideoPresets
{
    internal static void Migrate(JsonObject package, JsonObject local, Func<JsonObject, JsonObject> migrate)
    {
        var saved = (local["savedVideoPresetIds"] as JsonArray)?.Select(id => id?.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = local.Rows("exportPresets").Where(row => saved == null || saved.Contains(row.Text("id"))).ToArray();
        if (rows.Length > 0)
        {
            var batch = new JsonArray(rows.Select(row => Encode(row)["presets"]![0]!.DeepClone()).ToArray());
            var migrated = migrate(new() { ["version"] = 3, ["presets"] = batch });
            foreach (var row in rows)
            {
                SaveOverride(local, row, migrated);
            }
        }
        if (package["exportPresets"] is JsonObject legacy && legacy.Rows("presets").Any())
        {
            migrate(legacy.DeepClone().AsObject());
        }
        local.Remove("savedVideoPresetIds");
        local.Remove("exportPresets");
        local["videoPresetsMigrated"] = true;
    }

    internal static JsonArray Read(JsonObject archive, JsonObject? local = null)
    {
        var presets = new JsonArray();
        foreach (var item in archive["presets"]!.AsArray().OfType<JsonObject>())
        {
            if (item["settings"] is not JsonObject settings || !Guid.TryParse((string?)item["id"], out _) ||
                (((string?)settings["codec"])?.ToLowerInvariant() is not ("auto" or "h264")) ||
                (((string?)settings["container"])?.ToLowerInvariant() ?? "auto") is not ("auto" or "mp4") ||
                ((string?)settings["audioMode"])?.ToLowerInvariant() is not ("none" or "copy" or "aac"))
            {
                continue;
            }
            var quality = (int?)(settings["quality"] ?? settings["crf"]) ?? 20;
            var bitrateMode = ((string?)settings["rateControlMode"])?.ToLowerInvariant();
            var row = new JsonObject
            {
                ["id"] = item["id"]?.DeepClone(),
                ["name"] = item["name"]?.DeepClone(),
                ["quality"] = quality < 19 ? "high" : quality > 24 ? "small" : "balanced",
                ["videoBitrate"] = bitrateMode is "vbr" or "cbr" ? settings["videoBitrate"]?.DeepClone() : null,
                ["audioBitrate"] = settings["audioBitrate"]?.DeepClone(),
                ["muteAudio"] = ((string?)settings["audioMode"])?.ToLowerInvariant() == "none",
                ["encoder"] = ((string?)settings["encodingMode"])?.ToLowerInvariant() == "hardware" ? "hardware" : "automatic"
            };
            if (local?["videoOverrides"]?[row.Text("id").ToLowerInvariant()] is JsonObject overrides &&
                (overrides["settings"] == null || JsonNode.DeepEquals(overrides["settings"], settings)))
            {
                row["height"] = overrides["height"]?.DeepClone();
                if (overrides["quality"] is { } qualityChoice)
                {
                    row["quality"] = qualityChoice.DeepClone();
                }
                if (overrides.Flag("automaticBitrate"))
                {
                    row["videoBitrate"] = null;
                }
            }
            presets.Add(row);
        }
        return presets;
    }

    internal static void SaveOverride(JsonObject local, JsonObject row, JsonObject? archive = null)
    {
        local["videoOverrides"] ??= new JsonObject();
        var id = row.Text("id").ToLowerInvariant();
        var source = archive.Rows("presets").FirstOrDefault(item => string.Equals(item.Text("id"), id, StringComparison.OrdinalIgnoreCase));
        local["videoOverrides"]![id] = new JsonObject
        {
            ["settings"] = source?["settings"]?.DeepClone(),
            ["height"] = row["height"]?.DeepClone(),
            ["quality"] = row["quality"]?.DeepClone(),
            ["automaticBitrate"] = row["videoBitrate"] == null
        };
    }

    internal static void RemoveOverride(JsonObject local, string id)
        => (local["videoOverrides"] as JsonObject)?.Remove(id.ToLowerInvariant());

    internal static JsonObject Encode(JsonObject mobile, JsonObject? existing = null, JsonObject? local = null)
    {
        var id = mobile.Text("id");
        var original = existing.Rows("presets").FirstOrDefault(row => row.Text("id") == id);
        var settings = original?["settings"]?.DeepClone().AsObject() ?? new JsonObject();
        var previous = existing == null ? null : Read(existing, local).OfType<JsonObject>().FirstOrDefault(row => row.Text("id") == id);
        var hardware = mobile.Text("encoder") == "hardware";
        settings["codec"] ??= "H264";
        settings["container"] ??= "MP4";
        settings["preset"] ??= "medium";
        if (previous == null || previous.Text("encoder") != mobile.Text("encoder"))
        {
            settings["encodingMode"] = hardware ? "HARDWARE" : "SOFTWARE";
        }
        if (previous == null || previous.Text("videoBitrate") != mobile.Text("videoBitrate") ||
            previous.Text("quality") != mobile.Text("quality") || previous.Text("encoder") != mobile.Text("encoder"))
        {
            settings["rateControlMode"] = "VBR";
            settings["videoBitrate"] = (int?)mobile["videoBitrate"] ?? (mobile.Text("quality") switch
            {
                "high" => 14000000, "small" => 3000000, _ => 7000000
            });
            settings["quality"] = mobile.Text("quality") switch { "high" => 18, "small" => 25, _ => 20 };
        }
        if (previous == null || previous.Flag("muteAudio") != mobile.Flag("muteAudio"))
        {
            settings["audioMode"] = mobile.Flag("muteAudio") ? "None" : "Aac";
        }
        settings["audioBitrate"] ??= (int?)mobile["audioBitrate"] ?? 160000;
        return new()
        {
            ["version"] = 3,
            ["presets"] = new JsonArray(new JsonObject { ["id"] = id, ["name"] = mobile.Text("name"), ["settings"] = settings })
        };
    }
}
