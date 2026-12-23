using System.Runtime.InteropServices;
using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Mobile.Engine;
using AegiNext.Speech;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class VoiceLibraryTests
{
    [Fact]
    public async Task ModelOnlyTransferPreservesSelectedVersionWithoutSharingRecordingOrActivation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var directory = Path.Combine(root.FullName, "source");
            var speaker = SpeakerVoiceTraining.CreateRole("甲");
            var id = speaker.Id;
            var path = Path.Combine(root.FullName, "role.aegivoice");
            Guid modelId;
            using (var desktop = new EffectLibraryRepository(directory))
            {
                await desktop.LoadAsync();
                var wav = Path.Combine(root.FullName, "voice.wav");
                SpeakerWaveFile.Write(wav, Enumerable.Range(0, 16_000 * 4).Select(i => MathF.Sin(i * .2f)).ToArray());
                await desktop.RegisterVoiceSampleAsync(speaker, wav);
                var role = Assert.Single(desktop.Snapshot.Voices);
                var package = SpeakerModelCatalog.Packages.First(item => item.Kind == SpeakerModelKind.EMBEDDING);
                var embedding = new float[SpeakerModelCatalog.EmbeddingDimension(package.Id)];
                embedding[0] = 1;
                var vectors = role.Samples.ToDictionary(clip => clip.Sha256, _ => embedding);
                await desktop.AddVoiceModelAsync(SpeakerVoiceTraining.Create(role, role.Samples, package, vectors));
                role = Assert.Single(desktop.Snapshot.Voices);
                var version = SpeakerVoiceTraining.Create(role, role.Samples, package, vectors);
                await desktop.AddVoiceModelAsync(version);
                await desktop.ApplyVoiceModelAsync(speaker.Id, version.Id);
                modelId = version.Id;
                Assert.Equal(2, version.Version);
            }
            using var session = new MobileEngineSession();
            Run(session, new { kind = "voiceLibrary", directory, action = "export", id, path,
                hashes = Array.Empty<string>(), modelIds = new[] { modelId } });
            directory = Path.Combine(root.FullName, "target");
            var preview = Run(session, new { kind = "prepareEffectLibraryImport", directory, paths = new[] { path } }, true);
            var row = Assert.Single(preview.GetProperty("rows").EnumerateArray());
            Assert.Equal(0, row.GetProperty("voiceSampleCount").GetInt32());
            Assert.Equal(1, row.GetProperty("voiceModelCount").GetInt32());
            var decisions = new Dictionary<int, string> { [row.GetProperty("index").GetInt32()] = "import" };
            Run(session, new { kind = "commitEffectLibraryImport", directory, id = preview.GetProperty("id").GetGuid(), decisions });
            var state = Run(session, new { kind = "voices", directory }, true);
            var imported = Assert.Single(state.GetProperty("voices").EnumerateArray());
            Assert.Empty(imported.GetProperty("samples").EnumerateArray());
            var model = Assert.Single(imported.GetProperty("models").EnumerateArray());
            Assert.Equal(modelId, model.GetProperty("id").GetGuid());
            Assert.Equal(2, model.GetProperty("version").GetInt32());
            Assert.False(model.GetProperty("active").GetBoolean());
            Assert.False(model.GetProperty("compatible").GetBoolean());
            Assert.Throws<InvalidDataException>(() => Run(session, new { kind = "voiceLibrary", directory,
                action = "applyModel", id, modelId }));
            var deleted = Run(session, new { kind = "voiceLibrary", directory, action = "deleteModel", id, modelId });
            Assert.Empty(deleted.GetProperty("voices")[0].GetProperty("models").EnumerateArray());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void VoiceExcerptRejectsShortOrNonFiniteAudioAndPreservesOriginalOffset()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var directory = Path.Combine(root.FullName, "library");
            var path = Path.Combine(root.FullName, "sample.f32");
            var signal = Enumerable.Range(0, 16_000 * 4).Select(i => MathF.Sin(i * .2f)).ToArray();
            using var session = new MobileEngineSession();
            var created = Run(session, new { kind = "voiceLibrary", directory, action = "create", name = "甲" });
            var id = created.GetProperty("voices")[0].GetProperty("id").GetGuid();
            JsonElement Add(long endUs)
            {
                File.WriteAllBytes(path, MemoryMarshal.AsBytes(signal.AsSpan()));
                return Run(session, new { kind = "voiceLibrary", directory, action = "addSample", id,
                    path, source = "utterance", fileName = "source.mp4", offsetSamples = 160_000,
                    startUs = 10_000_000, endUs });
            }
            Assert.Throws<InvalidDataException>(() => Add(13_000_000));
            signal[^1] = float.NaN;
            Assert.Throws<InvalidDataException>(() => Add(14_000_000));
            signal[^1] = 0;
            var updated = Add(14_000_000);
            var sample = Assert.Single(updated.GetProperty("voices")[0].GetProperty("samples").EnumerateArray());
            Assert.Equal("utterance", sample.GetProperty("source").GetString());
            Assert.Equal(10, sample.GetProperty("start").GetDouble());
            Assert.Equal(14, sample.GetProperty("end").GetDouble());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(".aegivoice")]
    [InlineData(".aegilibrary")]
    public async Task TransfersOnlySelectedSamplesWithPreviewAndKeepsIndependentRoles(string extension)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var directory = Path.Combine(root.FullName, "source");
            using var session = new MobileEngineSession();
            var projectBefore = session.Save();
            var created = Run(session, new { kind = "voiceLibrary", directory, action = "create", name = "甲" });
            var id = created.GetProperty("voices")[0].GetProperty("id").GetGuid();
            var pcm = Path.Combine(root.FullName, "sample.f32");
            var signal = Enumerable.Range(0, 16_000 * 8).Select(i => MathF.Sin(i * .2f)).ToArray();
            File.WriteAllBytes(pcm, MemoryMarshal.AsBytes(signal.AsSpan()));
            var enrolled = Run(session, new { kind = "voiceLibrary", directory, action = "addSample", id,
                path = pcm, source = "range", fileName = "sample.mp4", startUs = 1_000_000, endUs = 5_000_000 });
            var sample = enrolled.GetProperty("voices")[0].GetProperty("samples")[0];
            Assert.Equal(4, sample.GetProperty("duration").GetDouble());
            Assert.NotEmpty(sample.GetProperty("peaks").EnumerateArray());
            var hash = sample.GetProperty("hash").GetString();
            var path = Path.Combine(root.FullName, "role" + extension);
            Run(session, new { kind = "voiceLibrary", directory, action = "export", id, path, hashes = new[] { hash } });
            Run(session, new { kind = "voiceLibrary", directory, action = "rename", id, name = "乙" });
            Assert.Equal(projectBefore, session.Save());

            directory = Path.Combine(root.FullName, "target");
            var preview = Run(session, new { kind = "prepareEffectLibraryImport", directory, paths = new[] { path } }, true);
            Assert.NotEmpty(preview.GetProperty("rows").EnumerateArray());
            Assert.Empty(Run(session, new { kind = "voices", directory }, true).GetProperty("voices").EnumerateArray());
            var decisions = preview.GetProperty("rows").EnumerateArray().ToDictionary(
                row => row.GetProperty("index").GetInt32(), row => row.GetProperty("decision").GetString());
            Run(session, new { kind = "commitEffectLibraryImport", directory, id = preview.GetProperty("id").GetGuid(), decisions });
            using var desktop = new EffectLibraryRepository(directory);
            await desktop.LoadAsync();
            var role = Assert.Single(desktop.Snapshot.Voices);
            Assert.Equal(id, role.Speaker.Id);
            Assert.Equal("甲", role.Speaker.Name);
            Assert.Equal(hash, Assert.Single(role.Samples).Sha256);
            var removed = Run(session, new { kind = "voiceLibrary", directory, action = "delete", id });
            Assert.Empty(removed.GetProperty("voices").EnumerateArray());
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static JsonElement Run(MobileEngineSession session, object request, bool query = false)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request);
        using var json = JsonDocument.Parse(query ? session.Query(bytes) : session.Command(bytes));
        return json.RootElement.Clone();
    }
}
