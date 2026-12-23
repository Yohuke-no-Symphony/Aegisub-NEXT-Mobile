using System.Text.Json;
using AegiNext.Speech;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class SpeechModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task ListingIsOfflineAndCoversAllKinds()
    {
        var speech = new MobileSpeech(directory.FullName);
        using var result = JsonDocument.Parse(await speech.ExecuteAsync("""{"action":"list"}"""u8.ToArray(), null, default));
        var rows = result.RootElement.GetProperty("models").EnumerateArray().ToArray();
        Assert.Equal(["embedding", "extraction", "segmentation", "whisper"],
            rows.Select(row => row.GetProperty("kind").GetString()).Distinct().Order());
        Assert.All(rows, row =>
        {
            Assert.False(row.GetProperty("installed").GetBoolean());
            Assert.StartsWith("https://", row.GetProperty("source").GetString());
            Assert.True(row.GetProperty("bytes").GetInt64() > 0);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BrokenWhisperImportAndCancelledDownloadDoNotChangeSelection(bool folder)
    {
        var speech = new MobileSpeech(directory.FullName);
        var path = Path.Combine(directory.FullName, "bad.bin");
        await File.WriteAllTextAsync(path, "broken");
        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            action = "import", kind = "whisper", paths = new[] { folder ? directory.FullName : path }
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => speech.ExecuteAsync(request, null, default));
        var model = WhisperModelCatalog.Models.First();
        var download = JsonSerializer.SerializeToUtf8Bytes(new { action = "download", kind = "whisper", id = model.Id });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speech.ExecuteAsync(download, null, new(true)));
        var store = new WhisperModelStore(directory.FullName);
        Assert.Equal(WhisperModelCatalog.Default.Id, store.ReadActiveModel()?.Id);
        Assert.Empty(store.ReadLocalModels());
        Assert.False(store.IsPresent(model));
    }

    [Fact]
    public async Task WhisperSnapshotSurvivesSelectionChangesAndRejectsMissingModels()
    {
        var store = new WhisperModelStore(directory.FullName);
        var speech = new MobileSpeech(directory.FullName);
        var first = WhisperModelCatalog.Default;
        var next = WhisperModelCatalog.Models.First(model => model.Id != first.Id);
        var pcm = Path.Combine(directory.FullName, "test.f32");
        await File.WriteAllBytesAsync(pcm, new byte[1600 * sizeof(float)]);
        Directory.CreateDirectory(store.DirectoryPath);
        using var missing = Command();
        await File.WriteAllTextAsync(store.GetPath(first), "first");
        using var queued = Command();
        await File.WriteAllTextAsync(store.GetPath(next), "next");
        await File.WriteAllTextAsync(Path.Combine(store.DirectoryPath, "active-model"), next.Id);
        Assert.Equal(next.Id, store.ReadActiveModel()?.Id);
        Assert.Null(speech.RequestedWhisper(missing.RootElement));
        Assert.Equal(first.Id, speech.RequestedWhisper(queued.RootElement)?.Id);
        using var legacy = JsonDocument.Parse("{}");
        Assert.Equal(next.Id, speech.RequestedWhisper(legacy.RootElement)?.Id);
        File.Delete(store.GetPath(first));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(queued.RootElement);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => speech.ExecuteAsync(bytes, null, default));
        Assert.Contains("Whisper", error.Message);

        JsonDocument Command()
        {
            using var ids = JsonDocument.Parse(speech.SelectedModelIds());
            return JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(new
            {
                action = "analyze", mode = "transcription", modelIds = ids.RootElement, pcm
            }));
        }
    }

    [Fact]
    public async Task MissingSpeakerSnapshotIsRejectedEvenIfOtherModelsArePresent()
    {
        var store = new SpeakerModelStore(directory.FullName);
        var speech = new MobileSpeech(directory.FullName);
        var pcm = Path.Combine(directory.FullName, "test.f32");
        await File.WriteAllBytesAsync(pcm, new byte[1600 * sizeof(float)]);
        foreach (var kind in new[] { SpeakerModelKind.SEGMENTATION, SpeakerModelKind.EMBEDDING })
        {
            var package = store.Catalog.First(row => row.Kind == kind);
            var folder = Directory.CreateDirectory(Path.Combine(store.DirectoryPath, package.Id)).FullName;
            using var file = File.Create(Path.Combine(folder, package.Files[0].Name));
            file.SetLength(package.Files[0].Length);
        }
        using var installed = JsonDocument.Parse(speech.SelectedModelIds());
        var segmentation = installed.RootElement.GetProperty("segmentation").GetString()!;
        var embedding = installed.RootElement.GetProperty("embedding").GetString()!;
        var other = store.Catalog.First(row => row.Kind == SpeakerModelKind.EMBEDDING && row.Id != embedding);
        var command = JsonSerializer.SerializeToUtf8Bytes(new
        {
            action = "analyze", mode = "speakers", modelIds = new { segmentation, embedding = other.Id }, pcm
        });
        await Assert.ThrowsAsync<FileNotFoundException>(() => speech.ExecuteAsync(command, null, default));
        var broken = JsonSerializer.SerializeToUtf8Bytes(new
        {
            action = "analyze", mode = "speakers", modelIds = installed.RootElement, pcm
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => speech.ExecuteAsync(broken, null, default));
        foreach (var id in new[] { segmentation, embedding })
        {
            using var unlocked = File.Open(Path.Combine(store.DirectoryPath, "." + id + ".lock"),
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    [Fact]
    public async Task BusyWhisperCannotBeUninstalledFromAnotherSession()
    {
        var store = new WhisperModelStore(directory.FullName);
        var model = WhisperModelCatalog.Models.First();
        Directory.CreateDirectory(store.DirectoryPath);
        await File.WriteAllTextAsync(store.GetPath(model), "in use");
        using var lease = new FileStream(store.GetPath(model) + ".lock", FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
        var remove = JsonSerializer.SerializeToUtf8Bytes(new { action = "remove", kind = "whisper", id = model.Id });
        var speech = new MobileSpeech(directory.FullName);
        await Assert.ThrowsAnyAsync<IOException>(() => speech.ExecuteAsync(remove, null, default));
        Assert.True(store.IsPresent(model));
    }

    public void Dispose() => directory.Delete(true);
}
