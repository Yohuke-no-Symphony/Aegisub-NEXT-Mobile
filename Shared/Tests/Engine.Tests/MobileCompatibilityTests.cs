using AegiNext.Export.Presets;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class MobileCompatibilityTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();

    [Fact]
    public void Version21OpensAndSavesAsVersion22()
    {
        using var session = new MobileEngineSession();
        var old = JsonNode.Parse(session.Save())!.AsObject();
        old["version"] = 21;
        old.Remove("speakers");
        var snapshot = JsonNode.Parse(session.Open(JsonSerializer.SerializeToUtf8Bytes(old)))!;
        Assert.Empty(snapshot["speakers"]!.AsArray());
        var saved = JsonNode.Parse(session.Save())!;
        Assert.Equal(22, saved["version"]!.GetValue<int>());
        Assert.Equal(old["id"]!.ToString(), saved["id"]!.ToString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void LegacySettingsUpgradeWithoutReexportingPresetsOrLocalState(int version)
    {
        var path = Path.Combine(folder.FullName, "input.aegisettings");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Add("manifest.json", JsonSerializer.Serialize(new { version }));
            Add("preferences.json", """{"Version":1,"Koumori":{"SnapEnabled":true,"MaximumSnapMilliseconds":321,"ModelSource":1,"ModelDirectory":"/private/local"}}""");
            Add("layouts.json", """{"Version":11,"Presets":[]}""");
            if (version < 6)
            {
                Add("export-presets.aegiexports", """{"version":3,"presets":[]}""");
            }
            if (version < 3)
            {
                Add("effect-scripts.json", "{}");
                using var stream = zip.CreateEntry("subtitle-styles.aegistyles").Open();
                using var embedded = new ZipArchive(stream, ZipArchiveMode.Create);
                embedded.CreateEntry("manifest.json");
            }
            if (version == 2)
            {
                Add("subtitle-color-tags.json", """{"version":1,"tags":[]}""");
            }
            if (version == 4)
            {
                Add("mcp-settings.json", "{}");
            }

            void Add(string name, string value)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(value);
            }
        }
        var current = JsonNode.Parse(MobileSettingsPackage.Inspect(path))!;
        Assert.Equal(version, current["version"]!.GetValue<int>());
        var target = Path.Combine(folder.FullName, "output.aegisettings");
        MobileSettingsPackage.Write(path, target, default, default, true);
        var portable = JsonNode.Parse(MobileSettingsPackage.Inspect(target))!;
        Assert.Equal(6, portable["version"]!.GetValue<int>());
        Assert.Null(portable["preferences"]!["Koumori"]!["SnapEnabled"]);
        Assert.Null(portable["preferences"]!["Koumori"]!["ModelDirectory"]);
        Assert.Null(portable["preferences"]!["Koumori"]!["ModelSource"]);
        Assert.Equal(321, portable["preferences"]!["Koumori"]!["MaximumSnapMilliseconds"]!.GetValue<int>());
        using var reopened = ZipFile.OpenRead(target);
        Assert.Null(reopened.GetEntry("export-presets.aegiexports"));
    }

    [Fact]
    public void PresetMigrationIsRepeatablePreservesExistingIdsAndSurvivesReopen()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var initial = Execute("upsert", first, "Mobile");
        Assert.Equal(first, Assert.Single(initial.Presets).Id);
        Execute("migrate", first, "Duplicate");
        Execute("migrate", second, "Mobile");
        var migrated = Execute("migrate", second, "Mobile");
        Assert.Equal(["Mobile", "Mobile (2)"], migrated.Presets.Select(row => row.Name).OrderBy(name => name.Length));
        Execute("delete", first, "");
        Assert.Equal(second, Assert.Single(Execute("list", default, "").Presets).Id);
    }

    private VideoExportPresetCollection Execute(string action, Guid id, string name)
    {
        using var session = new MobileEngineSession();
        var request = new JsonObject
        {
            ["kind"] = "videoPresets", ["directory"] = folder.FullName, ["action"] = action, ["id"] = id
        };
        if (action is "upsert" or "migrate")
        {
            request["exportPresets"] = JsonNode.Parse(VideoExportPresetStore.Serialize(new()
            {
                Presets = [new(id, name, new())]
            }));
        }
        return VideoExportPresetStore.Deserialize(session.Query(JsonSerializer.SerializeToUtf8Bytes(request)));
    }

    public void Dispose() => folder.Delete(true);
}
