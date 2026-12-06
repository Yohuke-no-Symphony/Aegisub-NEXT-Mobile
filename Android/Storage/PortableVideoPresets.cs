using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class PortableVideoPresets
{
    internal static JsonArray Read(JsonObject archive)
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
            presets.Add(new JsonObject
            {
                ["id"] = item["id"]?.DeepClone(),
                ["name"] = item["name"]?.DeepClone(),
                ["quality"] = quality < 19 ? "high" : quality > 24 ? "small" : "balanced",
                ["videoBitrate"] = bitrateMode is "vbr" or "cbr" ? settings["videoBitrate"]?.DeepClone() : null,
                ["audioBitrate"] = settings["audioBitrate"]?.DeepClone(),
                ["muteAudio"] = ((string?)settings["audioMode"])?.ToLowerInvariant() == "none",
                ["encoder"] = ((string?)settings["encodingMode"])?.ToLowerInvariant() == "hardware" ? "hardware" : "automatic"
            });
        }
        return presets;
    }

    internal static JsonObject Merge(JsonObject original, JsonArray oldPortable, JsonArray newPortable)
    {
        var result = original.DeepClone().AsObject();
        var rows = result["presets"]!.AsArray();
        var edited = newPortable.OfType<JsonObject>().ToDictionary(r => (string)r["id"]!, StringComparer.OrdinalIgnoreCase);
        foreach (var old in oldPortable.OfType<JsonObject>())
        {
            var id = (string)old["id"]!;
            var row = rows.OfType<JsonObject>().FirstOrDefault(r => string.Equals((string?)r["id"], id, StringComparison.OrdinalIgnoreCase));
            if (!edited.ContainsKey(id) && row is not null)
            {
                rows.Remove(row);
            }
        }
        foreach (var (id, mobile) in edited)
        {
            var old = oldPortable.OfType<JsonObject>().FirstOrDefault(r => string.Equals((string?)r["id"], id, StringComparison.OrdinalIgnoreCase));
            if (JsonNode.DeepEquals(mobile, old))
            {
                continue;
            }
            var row = rows.OfType<JsonObject>().FirstOrDefault(r => string.Equals((string?)r["id"], id, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                row = new() { ["id"] = id, ["settings"] = new JsonObject() };
                rows.Add(row);
            }
            row["name"] = mobile["name"]?.DeepClone();
            var settings = row["settings"]!.AsObject();
            settings["codec"] = "H264";
            settings["encodingMode"] = (string?)mobile["encoder"] == "hardware" ? "HARDWARE" : "SOFTWARE";
            settings["rateControlMode"] = "VBR";
            settings["preset"] ??= "medium";
            settings["videoBitrate"] = (int?)mobile["videoBitrate"] ?? ((string?)mobile["quality"] switch { "high" => 14000000, "small" => 3000000, _ => 7000000 });
            settings["audioMode"] = (bool?)mobile["muteAudio"] == true ? "None" : "Aac";
            settings["audioBitrate"] = (int?)mobile["audioBitrate"] ?? 160000;
            settings[(int?)result["version"] == 1 ? "crf" : "quality"] = (string?)mobile["quality"] switch { "high" => 18, "small" => 25, _ => 20 };
            if ((int?)result["version"] >= 3)
            {
                settings["container"] = "MP4";
            }
        }
        return result;
    }
}
