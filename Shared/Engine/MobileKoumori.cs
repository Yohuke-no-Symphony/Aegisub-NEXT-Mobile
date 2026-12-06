using System.Buffers;
using System.Text.Json;
using AegiNext.Koumori;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Mobile.Engine;

/// <summary>Runs offline timing analysis on a 16 kHz mono Float32 PCM file.</summary>
public static class MobileKoumori
{
    private static readonly SemaphoreSlim analysisGate = new(1, 1);

    /// <summary>Loads a verified model and returns the mobile timing prediction as UTF-8 JSON.</summary>
    public static async Task<byte[]> AnalyzeAsync(string modelDirectory, string pcmPath, long sampleCount,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelDirectory);
        ArgumentException.ThrowIfNullOrEmpty(pcmPath);
        await analysisGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var audio = new KoumoriPcmFile(pcmPath, sampleCount);
            KoumoriRuntimeEnvironment.DisableTelemetry();
            OrtEnv.Instance().DisableTelemetryEvents();
            using var analyzer = await KoumoriAnalyzer.LoadAsync(modelDirectory, cancellationToken).ConfigureAwait(false);
            var prediction = await analyzer.AnalyzeAsync(audio, progress: progress is null ? null : new KoumoriProgress(progress),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return Serialize(prediction).WrittenSpan.ToArray();
        }
        finally
        {
            analysisGate.Release();
        }
    }

    private static ArrayBufferWriter<byte> Serialize(KoumoriAnalysisResult prediction)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(buffer);
        json.WriteStartObject();
        json.WriteString("modelId", prediction.ModelId);
        json.WriteNumber("sampleRate", KoumoriAnalyzer.SAMPLE_RATE);
        json.WriteStartArray("segments");
        foreach (var segment in prediction.Segments)
        {
            json.WriteStartObject();
            json.WriteNumber("startSample", segment.StartSample);
            json.WriteNumber("endSample", segment.EndSample);
            json.WriteNumber("score", segment.Score);
            json.WriteNumber("slot", segment.Slot);
            json.WriteNumber("lane", segment.Lane);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("boundaries");
        foreach (var boundary in prediction.Boundaries)
        {
            json.WriteStartObject();
            json.WriteNumber("sample", boundary.Sample);
            json.WriteString("kind", boundary.Kind == KoumoriBoundaryKind.Start ? "start" : "end");
            json.WriteNumber("score", boundary.Score);
            json.WriteNumber("slot", boundary.Slot);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
        json.Flush();
        return buffer;
    }
}
