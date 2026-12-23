using AegiNext.Application.Speakers;
using AegiNext.Core.Timing;
using AegiNext.Speech;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AegiNext.Mobile.Engine;

internal sealed partial class MobileEffectLibrary
{
    private const int SAMPLE_RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int MAX_SAMPLE_SECONDS = 30;

    internal byte[] EditVoice(JsonElement request)
    {
        var action = request.RequiredString("action");
        if (action == "create")
        {
            var role = SpeakerVoiceTraining.CreateRole(request.RequiredString("name"));
            repository.CreateVoiceAsync(role).GetAwaiter().GetResult();
            return Voices(request);
        }
        var id = request.RequiredId("id");
        var voice = ReadSnapshot().Voices.FirstOrDefault(entry => entry.Speaker.Id == id)
            ?? throw new InvalidOperationException("角色已移除，请刷新声库。");
        switch (action)
        {
            case "rename":
                repository.RenameVoiceAsync(id, request.RequiredString("name").Trim()).GetAwaiter().GetResult();
                break;
            case "color":
                repository.SetVoiceColorAsync(id, request.RequiredString("color")).GetAwaiter().GetResult();
                break;
            case "delete":
                repository.RemoveVoiceAsync(id).GetAwaiter().GetResult();
                break;
            case "addSample":
                RegisterSample(request, voice);
                break;
            case "deleteSample":
                repository.RemoveVoiceSampleAsync(id, request.RequiredString("hash")).GetAwaiter().GetResult();
                break;
            case "audition":
                var clip = voice.Samples.First(item => item.Sha256 == request.RequiredString("hash"));
                using (var file = File.Open(request.RequiredString("path"), FileMode.CreateNew, FileAccess.Write))
                {
                    file.Write(clip.WavData.AsSpan());
                }
                return "{}"u8.ToArray();
            case "train":
                TrainVoice(request, voice);
                break;
            case "applyModel":
                var modelId = request.OptionalId("modelId");
                var extractor = modelId.HasValue ? Embedding(request) : null;
                if (modelId is { } selected && (extractor is null || !SpeakerModelCatalog.IsCompatible(
                    voice.Models.First(item => item.Id == selected), extractor)))
                {
                    throw new InvalidDataException("请先安装并选用与声纹模型匹配的提取器。");
                }
                using (extractor is null ? null : new SpeakerModelStore(request.RequiredString("root")).AcquireEmbedding(extractor, default))
                {
                    repository.ApplyVoiceModelAsync(id, modelId).GetAwaiter().GetResult();
                }
                break;
            case "deleteModel":
                repository.RemoveVoiceModelAsync(id, request.RequiredId("modelId")).GetAwaiter().GetResult();
                break;
            case "export":
                ExportVoice(request, voice);
                return "{}"u8.ToArray();
            default:
                throw new InvalidDataException("无法识别声库操作。");
        }
        return Voices(request);
    }

    private static SpeakerModelPackage? Embedding(JsonElement request) => request.OptionalString("root") is { } root
        ? new SpeakerModelStore(root).ReadActive(SpeakerModelKind.EMBEDDING) : null;

    private void RegisterSample(JsonElement request, SpeakerVoiceProfile voice)
    {
        var path = request.RequiredString("path");
        var name = request.RequiredString("fileName");
        var kind = request.RequiredString("source") switch
        {
            "file" => SpeakerVoiceOriginKind.FILE,
            "range" => SpeakerVoiceOriginKind.RANGE,
            "utterance" => SpeakerVoiceOriginKind.UTTERANCE,
            _ => throw new InvalidDataException("声样来源无效。")
        };
        using var input = File.OpenRead(path);
        var total = input.Length / sizeof(float);
        var first = kind == SpeakerVoiceOriginKind.FILE ? 0 : Position("startUs");
        var last = kind == SpeakerVoiceOriginKind.FILE ? Math.Min(total, MAX_SAMPLE_SECONDS * SAMPLE_RATE) : Position("endUs");
        var originOffset = request.Field("offsetSamples").ValueKind == JsonValueKind.Number
            ? request.GetProperty("offsetSamples").GetInt64() : 0;
        if (input.Length % sizeof(float) != 0 || originOffset < 0 || first < originOffset || last - originOffset > total ||
            last - first <= SpeakerVoiceTraining.MINIMUM_REFERENCE_SAMPLES || last - first > MAX_SAMPLE_SECONDS * SAMPLE_RATE)
        {
            throw new InvalidDataException("声样时长须大于 3 秒且不超过 30 秒。");
        }

        var samples = new float[last - first];
        input.Position = checked((first - originOffset) * sizeof(float));
        input.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
        if (samples.Any(value => !float.IsFinite(value)))
        {
            throw new InvalidDataException("声样数据无效。");
        }
        var origin = kind == SpeakerVoiceOriginKind.FILE ? new SpeakerVoiceOrigin(kind, name)
            : new SpeakerVoiceOrigin(kind, name, new MediaTime(first, SAMPLE_RATE), new MediaTime(last, SAMPLE_RATE));
        var wav = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            SpeakerWaveFile.Write(wav, samples);
            repository.RegisterVoiceSampleAsync(voice.Speaker, wav, origin, requireExisting: true).GetAwaiter().GetResult();
        }
        finally
        {
            File.Delete(wav);
        }

        long Position(string key) => SpeakerTimingRanges.Sample(new(request.GetProperty(key).GetInt64(), 1_000_000));
    }

    private void TrainVoice(JsonElement request, SpeakerVoiceProfile voice)
    {
        var package = Embedding(request) ?? throw new InvalidOperationException("请先安装并选用声纹提取器。");
        var store = new SpeakerModelStore(request.RequiredString("root"));
        var selected = SelectedSamples(request, voice);
        if (selected.Length == 0 || !selected.All(SpeakerVoiceTraining.IsEligible))
        {
            throw new InvalidDataException("请选择时长大于 3 秒的声样。");
        }
        using var lease = store.AcquireEmbedding(package, default);
        using var runtime = new SpeechRuntime(default);
        var vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var stage = Directory.CreateTempSubdirectory("voice-training-");
        try
        {
            foreach (var clip in selected)
            {
                var file = Path.Combine(stage.FullName, clip.Sha256 + ".wav");
                File.WriteAllBytes(file, clip.WavData.AsSpan());
                var audio = new SpeakerWaveFile(file);
                var vector = runtime.Encode(audio.Read(0, checked((int)audio.SampleCount)), lease.Path)
                    ?? throw new InvalidDataException("声样中未检测到有效人声。");
                vectors.Add(clip.Sha256, vector);
            }
            var model = SpeakerVoiceTraining.Create(voice, selected, package, vectors);
            repository.AddVoiceModelAsync(model).GetAwaiter().GetResult();
        }
        finally
        {
            stage.Delete(true);
        }
    }

    private static SpeakerVoiceClip[] SelectedSamples(JsonElement request, SpeakerVoiceProfile voice)
    {
        var hashes = request.Field("hashes").EnumerateArray().Select(item => item.GetString()).ToHashSet(StringComparer.Ordinal);
        var samples = voice.Samples.Where(clip => hashes.Contains(clip.Sha256)).ToArray();
        if (samples.Length != hashes.Count)
        {
            throw new InvalidDataException("声库已更新，请重新选择。");
        }
        return samples;
    }

    private void ExportVoice(JsonElement request, SpeakerVoiceProfile voice)
    {
        var path = request.RequiredString("path");
        var ids = Selection(request, "modelIds");
        var samples = SelectedSamples(request, voice);
        var models = voice.Models.Where(item => ids.Contains(item.Id)).ToArray();
        if (models.Length != ids.Count)
        {
            throw new InvalidDataException("声库已更新，请重新选择。");
        }
        var selected = voice with
        {
            Samples = [.. samples],
            Models = [.. models],
            ActiveModelId = null,
            LastModelVersion = 0,
            IsPartial = samples.Length != voice.Samples.Length || models.Length != voice.Models.Length
        };
        var write = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".aegivoice" => transfer.ExportVoiceAsync(selected, path),
            ".aegilibrary" => transfer.ExportPackageAsync([], [], path, includeFonts: false, voices: [selected]),
            _ => throw new InvalidDataException("请使用 .aegivoice 或 .aegilibrary 文件。")
        };
        write.GetAwaiter().GetResult();
    }

    internal byte[] Voices(JsonElement request)
    {
        var library = ReadSnapshot();
        var package = Embedding(request);
        var summary = request.OptionalBool("summary") == true;
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("extractor", package?.Name);
            writer.WriteStartArray("voices");
            foreach (var voice in library.Voices)
            {
                writer.WriteStartObject();
                writer.WriteString("id", voice.Speaker.Id);
                writer.WriteString("name", voice.Speaker.Name);
                writer.WriteString("color", voice.Speaker.Color);
                writer.WriteStartArray("samples");
                if (!summary)
                {
                    foreach (var clip in voice.Samples)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("hash", clip.Sha256);
                        writer.WriteString("fileName", clip.Origin?.FileName);
                        writer.WriteString("source", clip.Origin?.Kind.ToString().ToLowerInvariant());
                        if (clip.Origin is { Start: { } start, End: { } end })
                        {
                            writer.WriteNumber("start", (double)start.Numerator / start.Denominator);
                            writer.WriteNumber("end", (double)end.Numerator / end.Denominator);
                        }
                        writer.WriteNumber("duration", (double)clip.Duration.Numerator / clip.Duration.Denominator);
                        writer.WriteBoolean("eligible", SpeakerVoiceTraining.IsEligible(clip));
                        writer.WriteStartArray("peaks");
                        var peaks = SpeakerVoiceWaveform.GetPeaks(clip);
                        for (var i = 0; i < peaks.Length; i += 16)
                        {
                            var peak = 0f;
                            foreach (var value in peaks.AsSpan(i, Math.Min(16, peaks.Length - i)))
                            {
                                peak = Math.Max(peak, value);
                            }
                            writer.WriteNumberValue(peak);
                        }
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndArray();
                writer.WriteStartArray("models");
                foreach (var model in voice.Models)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", model.Id);
                    writer.WriteNumber("version", model.Version);
                    writer.WriteString("extractor", model.Compatibility.ModelId);
                    writer.WriteNumber("count", model.SampleCount);
                    writer.WriteBoolean("compatible", SpeakerModelCatalog.IsCompatible(model, package));
                    writer.WriteBoolean("active", model.Id == voice.ActiveModelId);
                    if (model.Metadata.Consistency is { } consistency)
                    {
                        writer.WriteNumber("consistency", consistency);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }
}
