using System.Text.Json.Nodes;
using AegiNext.Export.Presets;
using AegiNext.Mobile.Engine;
using Xunit;

namespace AegiNext.Mobile.AndroidApp;

public sealed class PortableVideoPresetsTests
{
    [Fact]
    public void MigrateLocalAndLegacySettingsRetainsMobileHeightUntilDesktopSettingsChange()
    {
        var id = Guid.NewGuid().ToString();
        var row = new JsonObject { ["id"] = id, ["name"] = "本机", ["height"] = 720, ["quality"] = "small" };
        var local = new JsonObject { ["exportPresets"] = new JsonArray(row), ["savedVideoPresetIds"] = new JsonArray(id) };
        var legacy = PortableVideoPresets.Encode(new() { ["id"] = Guid.NewGuid().ToString(), ["name"] = "桌面" });
        var package = new JsonObject { ["version"] = 5, ["exportPresets"] = legacy };
        var archive = new JsonObject { ["presets"] = new JsonArray() };
        PortableVideoPresets.Migrate(package, local, batch =>
        {
            foreach (var incoming in batch.Rows("presets"))
            {
                archive["presets"]!.AsArray().Add(incoming.DeepClone());
            }
            return archive;
        });
        Assert.True(local.Flag("videoPresetsMigrated"));
        Assert.Null(local["exportPresets"]);
        Assert.Null(local["savedVideoPresetIds"]);
        Assert.Equal(2, archive.Rows("presets").Count());
        JsonObject Mobile() => PortableVideoPresets.Read(archive, local).OfType<JsonObject>().Single(value => value.Text("id") == id);
        Assert.Equal(720, Mobile().Number("height"));
        archive.Rows("presets").Single(value => value.Text("id") == id)["settings"]!["videoBitrate"] = 2500000;
        Assert.Null(Mobile()["height"]);
        Assert.Equal(2500000, Mobile().Number("videoBitrate"));
        PortableVideoPresets.Migrate(new() { ["version"] = 6 }, local, _ => throw new InvalidOperationException());
    }

    [Fact]
    public void MobileOverridesSurviveMigrationWithoutEnteringLibraryPayload()
    {
        var row = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(), ["name"] = "小屏", ["height"] = 540, ["encoder"] = "hardware",
            ["quality"] = "high", ["muteAudio"] = true, ["videoBitrate"] = null
        };
        var portable = PortableVideoPresets.Encode(row);
        var saved = VideoExportPresetStore.Deserialize(System.Text.Encoding.UTF8.GetBytes(portable.ToJsonString()));
        Assert.Single(saved.Presets);
        Assert.DoesNotContain("height", portable.ToJsonString());
        var local = new JsonObject();
        PortableVideoPresets.SaveOverride(local, row);
        var restored = PortableVideoPresets.Read(portable, local).Single()!;
        Assert.Equal(540, (int?)restored["height"]);
        Assert.Equal("high", restored.Text("quality"));
        Assert.Null(restored["videoBitrate"]);
        Assert.True(restored.Flag("muteAudio"));
        PortableVideoPresets.RemoveOverride(local, row.Text("id"));
        Assert.Null(PortableVideoPresets.Read(portable, local).Single()!["height"]);
    }

    [Fact]
    public void MigrateAndDeleteThroughLibraryDoNotDuplicateOrResurrectLegacySettings()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var engine = new MobileEngineSession();
            var id = Guid.NewGuid().ToString();
            var source = PortableVideoPresets.Encode(new() { ["id"] = id, ["name"] = "A", ["videoBitrate"] = 1250000 });
            JsonObject Query(string action, JsonObject? batch = null)
            {
                var bytes = engine.Query(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
                {
                    kind = "videoPresets", directory = root.FullName, action, id, exportPresets = batch
                }));
                return JsonNode.Parse(bytes)!.AsObject();
            }
            Query("migrate", source);
            var repeated = Query("migrate", source);
            Assert.Single(repeated.Rows("presets"));
            var changed = PortableVideoPresets.Read(repeated).Single()!.AsObject();
            changed["name"] = "B";
            var result = Query("upsert", PortableVideoPresets.Encode(changed, repeated));
            Assert.Equal("B", result.Rows("presets").Single().Text("name"));
            Assert.Equal(1250000, result.Rows("presets").Single()["settings"].Number("videoBitrate"));
            Query("delete");
            Assert.Empty(Query("list").Rows("presets"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
