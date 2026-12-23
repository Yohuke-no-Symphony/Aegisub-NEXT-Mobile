using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Core.Timing;
using AegiNext.Speech;
using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

public sealed partial class MobileSpeech
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;

    private async Task<byte[]> AnalyzeAsync(JsonElement command, IProgress<double>? progress, CancellationToken token)
    {
        var mode = command.RequiredString("mode");
        var device = command.OptionalString("device") ?? "auto";
        var pcm = command.RequiredString("pcm");
        using var input = new KoumoriPcmFile(pcm, new FileInfo(pcm).Length / sizeof(float));
        var start = Sample(command.OptionalDouble("start") ?? 0);
        var end = Math.Min(input.SampleCount, Sample(command.OptionalDouble("end") ?? (double)input.SampleCount / RATE));
        if (start < 0 || end <= start)
        {
            throw new InvalidDataException("无效的分析区间。");
        }
        if (mode == "speakers")
        {
            if (device is not ("auto" or "cpu"))
            {
                throw new NotSupportedException($"sherpa-onnx cannot run on {device}.");
            }
            return await AnalyzeSpeakersAsync(command, input, start, end, device, progress, token).ConfigureAwait(false);
        }
        if (mode is not ("transcription" or "fill"))
        {
            throw new InvalidDataException("Unknown speech mode.");
        }
        if (RequestedWhisper(command) is not { } model || !whisper.IsPresent(model))
        {
            throw new InvalidOperationException("请先安装并选用 Whisper 模型。");
        }
        using var lease = await whisper.AcquireAsync(model, token).ConfigureAwait(false);
        var language = command.OptionalString("language") ?? "auto";
        if (model.EnglishOnly && language is not ("en" or "auto"))
        {
            throw new InvalidDataException("当前 Whisper 模型只支持英语。");
        }
        var backend = device == "auto" ? "cpu" : device;
        using var encoder = backend == "coreml" && WhisperAccelerationPackage.Find(model, "coreml") is { } package
            ? EncoderLock(package, false) : null;
        if (backend == "coreml" && (encoder is null ||
            !await WhisperAccelerationAssets.VerifyAsync(whisper, model, "coreml", token).ConfigureAwait(false)))
        {
            throw new InvalidDataException("当前 Whisper 模型缺少有效的 Core ML 加速包。");
        }
        if (backend != "cpu" && (!OperatingSystem.IsIOS() || backend is not ("coreml" or "gpu")))
        {
            throw new NotSupportedException($"Whisper cannot run on {device}.");
        }
        using var runtime = new SpeechRuntime(token);
        runtime.OpenWhisper(whisper.GetPath(model), backend);
        var rows = new List<(Guid Id, double Start, double End, string Text)>();
        var ranges = mode == "fill" ? command.GetProperty("intervals").EnumerateArray().ToArray() : [command];
        for (var index = 0; index < ranges.Length; index++)
        {
            var item = ranges[index];
            var from = mode == "fill" ? Sample(item.GetProperty("start").GetDouble()) : start;
            var to = mode == "fill" ? Sample(item.GetProperty("end").GetDouble()) : end;
            if (from < 0 || from >= to || to > input.SampleCount + 1)
            {
                throw new InvalidDataException("字幕时间区间无效。");
            }
            to = Math.Min(to, input.SampleCount);
            var text = new List<string>();
            // Native Whisper accepts an int sample count. Process long files in bounded, contiguous windows.
            for (var offset = from; offset < to; offset += 300 * RATE)
            {
                var count = (int)Math.Min(to - offset, 300 * RATE);
                var samples = new float[count];
                await input.ReadAsync(offset, samples, token).ConfigureAwait(false);
                var segments = runtime.Transcribe(samples, model.EnglishOnly ? "en" : language, (done, total) =>
                    progress?.Report((index + (offset - from + (double)count * done / total) / (to - from)) / ranges.Length));
                foreach (var segment in segments)
                {
                    if (mode == "fill")
                    {
                        text.Add(segment.Text);
                        continue;
                    }
                    var left = (double)offset / RATE + segment.StartTimeUs / 1e6;
                    var right = Math.Min((double)(offset + count) / RATE, (double)offset / RATE + segment.EndTimeUs / 1e6);
                    if (right > left)
                    {
                        rows.Add((Guid.NewGuid(), left, right, segment.Text));
                    }
                }
            }
            if (mode == "fill")
            {
                rows.Add((item.RequiredId("id"), item.GetProperty("start").GetDouble(), item.GetProperty("end").GetDouble(),
                    string.Join(language is "zh" or "ja" ? "" : " ", text)));
            }
        }
        token.ThrowIfCancellationRequested();
        return Result(device, backend, writer =>
        {
            foreach (var row in rows)
            {
                BeginRow(writer, row.Id, row.Start, row.End, row.Text, 0);
                writer.WriteEndObject();
            }
        });
    }

    private static long Sample(double seconds) => checked((long)Math.Round(seconds * RATE));

    internal static IReadOnlyList<KoumoriAnalysisRange>? TimingRanges(JsonElement command, long start, long end)
    {
        if (command.Field("timing") is not { ValueKind: JsonValueKind.Array } timing)
        {
            return null;
        }
        var segments = timing.EnumerateArray().Select(item => new KoumoriSegment(
            item.GetProperty("startSample").GetInt64(), item.GetProperty("endSample").GetInt64(), 0, 0)).ToArray();
        return SpeakerTimingRanges.Clip(segments, new(start, end), null);
    }

    private async Task<byte[]> AnalyzeSpeakersAsync(JsonElement command, KoumoriPcmFile input, long start, long end,
        string device, IProgress<double>? progress, CancellationToken token)
    {
        var target = command.OptionalId("speakerId");
        using var lease = await AcquireSpeakersAsync(command, target.HasValue, token).ConfigureAwait(false);
        var package = speakers.Catalog.Single(row => row.Id == lease.EmbeddingModelId);
        var models = new SpeakerAnalysisModels(lease.SegmentationPath, lease.EmbeddingPath, lease.EnrollmentPath,
            lease.ExtractionPath, lease.EmbeddingModelId);
        using var library = new EffectLibraryRepository(command.RequiredString("library"));
        await library.LoadAsync(token).ConfigureAwait(false);
        var voices = library.Snapshot.Voices;
        var directory = Directory.CreateTempSubdirectory("aeginext-analysis-");
        var excerpts = Directory.CreateTempSubdirectory("aeginext-voices-");
        try
        {
            var wav = Path.Combine(directory.FullName, SpeakerInferencePipeline.INPUT);
            await SpeakerWaveFile.WriteAnalysisInputAsync(wav, input, new(start, end),
                (done, total) => progress?.Report(0.05 * done / total), token).ConfigureAwait(false);
            var source = new SpeakerWaveFile(wav);
            await using var cache = new SpeakerEmbeddingCache(root);
            var snapshot = await SpeakerVoiceSnapshot.PrepareAsync(voices, package, lease.EnrollmentPath is not null,
                cache, directory.FullName, token, target.HasValue ? new HashSet<Guid> { target.Value } : null).ConfigureAwait(false);
            if (target.HasValue && snapshot.IncompatibleModels.Any(item => item.RoleId == target))
            {
                throw new InvalidDataException("声纹模型与当前提取器不兼容。");
            }
            if (target.HasValue && !snapshot.References.Any(item => item.RoleId == target.Value))
            {
                throw new InvalidDataException("指定角色缺少有效声样。");
            }
            using var runtime = new SpeechRuntime(token, models);
            var timing = TimingRanges(command, start, end);
            var snap = command.Field("maximumSnapMilliseconds") is { ValueKind: JsonValueKind.Number } field
                ? Math.Clamp(field.GetInt32(), 1, 1000) : 250;
            var request = new SpeakerInferenceRequest(models, snapshot.References, target.HasValue ? [target.Value] : null,
                timing, snapshot.Templates, snapshot.Batch.Hits);
            var output = SpeakerInferencePipeline.Analyze(request, source, runtime, directory.FullName,
                (stage, done, total) =>
                {
                    var fraction = total > 0 ? (double)done / total : 0;
                    progress?.Report(stage switch
                    {
                        SpeakerInferencePipeline.DIARIZE => .05 + .65 * fraction,
                        SpeakerInferencePipeline.REFERENCES => .7 + .1 * fraction,
                        _ => .8 + .19 * fraction
                    });
                }, token);
            if (output.Computed is { } computed)
            {
                await cache.WriteAsync(snapshot.Batch, computed, token).ConfigureAwait(false);
            }
            var range = new MediaTimeRange(new(start, RATE), new(end, RATE));
            var turns = SpeakerTimingAlignment.Align(output.Turns, timing, source.SampleCount, range, directory.FullName,
                snap, target.HasValue, token, output.Speakers, output.SentenceSpeakers);
            using var result = new SpeakerAnalysisResult(Guid.NewGuid(), start * 1000000 / RATE, end * 1000000 / RATE,
                directory.FullName, output.Speakers, turns);
            var preview = SpeakerAnalysisPreview.Create(result, range, voices.ToDictionary(v => v.Speaker.Id, v => v.Speaker));
            var roles = preview.Speakers.ToDictionary(row => row.Id);
            var paths = new Dictionary<Guid, string>();
            foreach (var row in preview.Turns.Where(row => row.HasTargetAudio))
            {
                var path = Path.Combine(excerpts.FullName, row.Id + ".wav");
                await result.WriteExcerptAsync(row.SourceIndex, true, path, token).ConfigureAwait(false);
                paths.Add(row.Id, path);
            }
            token.ThrowIfCancellationRequested();
            if (paths.Count == 0)
            {
                excerpts.Delete();
            }
            return Result(device, "cpu", writer =>
            {
                foreach (var row in preview.Turns)
                {
                    BeginRow(writer, row.Id, (double)SpeakerTimingRanges.Sample(row.Start) / RATE,
                        (double)SpeakerTimingRanges.Sample(row.End) / RATE, row.Text, row.VoiceMatchScore ?? 0);
                    if (roles.TryGetValue(row.SpeakerId, out var role))
                    {
                        writer.WriteString("speakerId", role.Id);
                        writer.WriteString("speakerName", role.Name);
                        writer.WriteString("speakerColor", role.Color);
                    }
                    writer.WriteString("groupId", row.GroupId?.ToString());
                    writer.WriteString("recognizedSpeakerId", row.RecognizedSpeakerId?.ToString());
                    writer.WriteString("reviewReason", row.ReviewReason);
                    writer.WriteString("isolatedAudioPath", paths.GetValueOrDefault(row.Id));
                    writer.WriteBoolean("isOverlap", row.IsOverlap);
                    writer.WriteBoolean("canReviewTogether", row.CanReviewTogether);
                    writer.WriteBoolean("tooShort", row.IsTooShort);
                    writer.WriteEndObject();
                }
            });
        }
        catch
        {
            if (Directory.Exists(excerpts.FullName))
            {
                excerpts.Delete(true);
            }
            throw;
        }
        finally
        {
            if (Directory.Exists(directory.FullName))
            {
                directory.Delete(true);
            }
        }
    }

    private static byte[] Result(string requested, string backend, Action<Utf8JsonWriter> write) => EngineSnapshot.Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("requestedBackend", requested);
        writer.WriteString("backend", backend);
        writer.WriteStartArray("rows");
        write(writer);
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    private static void BeginRow(Utf8JsonWriter writer, Guid id, double start, double end, string text, double score)
    {
        writer.WriteStartObject();
        writer.WriteString("id", id);
        writer.WriteNumber("start", start);
        writer.WriteNumber("end", end);
        writer.WriteString("text", text);
        writer.WriteNumber("score", score);
    }
}
