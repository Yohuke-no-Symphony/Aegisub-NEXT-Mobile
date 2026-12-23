using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    public IReadOnlyList<(Guid Id, string Name, string Color)> ListVoices()
    {
        using var reader = new MobileEngineSession();
        var data = reader.Query(EngineJson.Bytes(new JsonObject
        {
            ["kind"] = "voices", ["directory"] = library, ["root"] = root, ["summary"] = true
        }));
        return EngineJson.Object(data).Rows("voices")
            .Select(role => (Guid.Parse(role.Text("id")), role.Text("name"), role.Text("color"))).ToArray();
    }

    public void RegisterVoiceTurn(Guid roleId, long startUs, long endUs) =>
        Guard(() => RegisterVoiceRange(roleId, startUs / 1e6, endUs / 1e6, "utterance", default));

    public Task RegisterVoiceSelection(Guid roleId, CancellationToken token)
    {
        var range = TimelineSelection ?? throw new InvalidOperationException("请先选择播放范围。");
        return RegisterVoiceRange(roleId, range.Start, range.End, "range", token);
    }

    public void PickVoiceSample(Guid roleId)
    {
        if (pendingAction is not null)
        {
            throw new InvalidOperationException("请先关闭当前文件选择器。");
        }
        Pick("voiceSample", new() { ["role"] = roleId.ToString() }, mimeType: "audio/*", persist: false);
    }

    private async Task RegisterVoiceRange(Guid roleId, double start, double end, string source, CancellationToken token)
    {
        if (audioPcm is not { } pcm || mediaFile is not { } file)
        {
            throw new InvalidOperationException("请先选择含音频的媒体。");
        }
        var first = (long)Math.Round(Math.Max(0, start + Origin) * 1e6);
        var last = (long)Math.Round(Math.Min(pcm.Duration, end + Origin) * 1e6);
        if (last - first is <= 3_000_000 or > 30_000_000)
        {
            throw new InvalidDataException("声样时长须大于 3 秒且不超过 30 秒。");
        }
        var decoded = await pcm.GetPcmAsync(_ => { }, token);
        if (disposed || !ReferenceEquals(pcm, audioPcm))
        {
            throw new OperationCanceledException();
        }
        await Task.Run(() =>
        {
            var path = Path.Combine(activity.CacheDir!.AbsolutePath, Guid.NewGuid().ToString("N") + ".f32");
            try
            {
                var offset = AudioPcmFile.TimingSamples(first / 1e6);
                AudioPcmFile.WriteTimingInput(decoded, path, AudioPcmFile.TimingSamples(last / 1e6) - offset,
                    _ => { }, token, offset);
                using var editor = new MobileEngineSession();
                editor.Command(EngineJson.Bytes(new JsonObject
                {
                    ["kind"] = "voiceLibrary", ["directory"] = library, ["root"] = root, ["action"] = "addSample",
                    ["id"] = roleId, ["source"] = source, ["path"] = path, ["fileName"] = Path.GetFileName(file),
                    ["startUs"] = first, ["endUs"] = last, ["offsetSamples"] = offset
                }));
            }
            finally
            {
                File.Delete(path);
            }
        }, token);
    }
}
