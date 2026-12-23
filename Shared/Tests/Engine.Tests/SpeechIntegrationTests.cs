using System.IO.Compression;
using System.Text.Json;
using AegiNext.Mobile.Engine;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class SpeechIntegrationTests
{
    [Fact]
    public void TimingReuseClipsSentencesToTheRequestedAudioSlice()
    {
        using var request = JsonDocument.Parse("""
            {"timing":[{"startSample":0,"endSample":16000},{"startSample":20000,"endSample":50000},
                       {"startSample":60000,"endSample":80000}]}
            """);
        var ranges = MobileSpeech.TimingRanges(request.RootElement, 4000, 40000);
        Assert.Equal([(0L, 12000L), (16000L, 36000L)], ranges!.Select(value => (value.StartSample, value.EndSample)));
        using var empty = JsonDocument.Parse("{}");
        Assert.Null(MobileSpeech.TimingRanges(empty.RootElement, 4000, 40000));
    }

    [Fact]
    public void V6SettingsDoNotRequireOrSupplyExportPresets()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "desktop.aegisettings");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                Add("manifest.json", """{"version":6}""");
                Add("layouts.json", """{"Version":11,"Presets":[]}""");
                Add("preferences.json", """{"Version":1,"Koumori":{"Enabled":true}}""");

                void Add(string name, string json)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(json);
                }
            }
            using var inspected = JsonDocument.Parse(MobileSettingsPackage.Inspect(file));
            Assert.Empty(inspected.RootElement.GetProperty("exportPresets").GetProperty("presets").EnumerateArray());
            var target = Path.Combine(folder.FullName, "portable.aegisettings");
            MobileSettingsPackage.Write(file, target, default, default, true);
            using var reopened = ZipFile.OpenRead(target);
            Assert.Null(reopened.GetEntry("export-presets.aegiexports"));
            Assert.Equal(6, JsonDocument.Parse(MobileSettingsPackage.Inspect(target)).RootElement.GetProperty("version").GetInt32());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void SpeakerTracksAreCommittedTogetherAndReopenWithOriginalIdentity()
    {
        using var session = new MobileEngineSession();
        using var state = JsonDocument.Parse(session.Query("""{"kind":"state"}"""u8));
        var project = state.RootElement.GetProperty("id").GetGuid();
        var speaker = Guid.NewGuid();
        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            kind = "applyKoumoriTiming", projectId = project, name = "Dialogue",
            intervals = Enumerable.Range(0, 2).Select(i => new
            {
                id = Guid.NewGuid(), text = "你好" + i, speakerId = speaker, speakerName = "甲", speakerColor = "#204099",
                start = new { numerator = i, denominator = 1 }, end = new { numerator = i + 2, denominator = 1 }
            })
        });
        session.Command(request);
        var saved = session.Save();
        using var undo = JsonDocument.Parse(session.Command("""{"kind":"undo"}"""u8));
        Assert.Empty(undo.RootElement.GetProperty("speakers").EnumerateArray());
        using var reopened = JsonDocument.Parse(session.Open(saved));
        Assert.Equal("甲", reopened.RootElement.GetProperty("speakers")[0].GetProperty("name").GetString());
        var tracks = reopened.RootElement.GetProperty("tracks").EnumerateArray().Where(t => t.TryGetProperty("speakerId", out _)).ToArray();
        Assert.Equal(2, tracks.Length);
        Assert.All(tracks, track => Assert.Equal(speaker, track.GetProperty("cues")[0].GetProperty("speakerId").GetGuid()));
        Assert.Equal("你好0", tracks[0].GetProperty("cues")[0].GetProperty("text").GetString());
        Assert.Throws<InvalidOperationException>(() => session.Command(request));
    }
}
