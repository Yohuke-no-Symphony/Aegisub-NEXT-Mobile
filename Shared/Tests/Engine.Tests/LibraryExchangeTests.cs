using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Export.Presets;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class LibraryExchangeTests
{
    [Theory]
    [InlineData(".aegiexports")]
    [InlineData(".aegilibrary")]
    public async Task PresetSelectionSurvivesPreviewCommitAndDesktopReopen(string extension)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Combine(root.FullName, "input");
            var output = Path.Combine(root.FullName, "output");
            var path = Path.Combine(root.FullName, "presets" + extension);
            var id = Guid.NewGuid();
            using (var repository = new EffectLibraryRepository(input))
            using (var presets = new VideoExportPresetLibrary(repository))
            {
                await presets.LoadAsync();
                await presets.UpsertAsync(new(id, "selected", new()));
                await presets.UpsertAsync(new(Guid.NewGuid(), "other", new()));
            }
            using var session = new MobileEngineSession();
            using var current = JsonDocument.Parse(session.Query(JsonSerializer.SerializeToUtf8Bytes(new
            {
                kind = "effectLibrary", directory = input
            })));
            Assert.Equal(2, current.RootElement.GetProperty("exportPresets").GetArrayLength());
            session.Command(JsonSerializer.SerializeToUtf8Bytes(new
            {
                kind = "exportEffectLibrary", directory = input, path, exportPresetIds = new[] { id },
                revision = current.RootElement.GetProperty("revision").GetGuid()
            }));
            using var preview = JsonDocument.Parse(session.Query(JsonSerializer.SerializeToUtf8Bytes(new
            {
                kind = "prepareEffectLibraryImport", directory = output, paths = new[] { path }
            })));
            var row = Assert.Single(preview.RootElement.GetProperty("rows").EnumerateArray());
            Assert.Equal("export_preset", row.GetProperty("kind").GetString());
            var decisions = new Dictionary<int, string> { [row.GetProperty("index").GetInt32()] = "import" };
            session.Command(JsonSerializer.SerializeToUtf8Bytes(new
            {
                kind = "commitEffectLibraryImport", directory = output,
                id = preview.RootElement.GetProperty("id").GetGuid(), decisions
            }));
            using var reopened = new EffectLibraryRepository(output);
            await reopened.LoadAsync();
            Assert.Equal(id, Assert.Single(reopened.Snapshot.ExportPresets.Presets).Id);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
