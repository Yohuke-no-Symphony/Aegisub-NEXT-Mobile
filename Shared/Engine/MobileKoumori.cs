using System.Buffers;
using System.Text.Json;
using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

/// <summary>Runs offline timing analysis on a 16 kHz mono Float32 PCM file.</summary>
public static class MobileKoumori
{
    /// <summary>Loads a verified model and returns the mobile timing prediction as UTF-8 JSON.</summary>
    public static async Task<byte[]> AnalyzeAsync(string modelDirectory, string pcmPath, long sampleCount,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Cpu });
        return await session.AnalyzeAsync(modelDirectory, pcmPath, sampleCount, progress, cancellationToken).ConfigureAwait(false);
    }

    internal static ArrayBufferWriter<byte> Serialize(KoumoriAnalysisResult prediction, MobileKoumoriBackend backend,
        MobileKoumoriBackend requestedBackend, string? fallbackReason, string? variant, string? profile,
        double loadMilliseconds, bool reusedSession, KoumoriAnalysisMetrics metrics)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(buffer);
        json.WriteStartObject();
        json.WriteString("modelId", prediction.ModelId);
        json.WriteNumber("sampleRate", KoumoriAnalyzer.SAMPLE_RATE);
        json.WriteString("backend", BackendName(backend));
        json.WriteString("requestedBackend", BackendName(requestedBackend));
        if (fallbackReason is not null)
        {
            json.WriteString("fallbackReason", fallbackReason);
        }
        if (variant is not null)
        {
            json.WriteString("encoderVariant", variant);
        }
        if (profile is not null)
        {
            json.WriteString("encoderProfile", profile);
        }
        json.WriteBoolean("reusedSession", reusedSession);
        json.WriteStartObject("timingsMilliseconds");
        json.WriteNumber("modelLoad", loadMilliseconds);
        json.WriteNumber("analysis", metrics.TotalMilliseconds);
        json.WriteNumber("pcmRead", metrics.PcmMilliseconds);
        json.WriteNumber("features", metrics.FrontendMilliseconds);
        json.WriteNumber("encoderFeatures", metrics.EncoderFrontendMilliseconds);
        json.WriteNumber("encoder", metrics.EncoderMilliseconds);
        json.WriteNumber("heads", metrics.HeadsMilliseconds);
        json.WriteNumber("decode", metrics.DecodeMilliseconds);
        json.WriteNumber("chunks", metrics.Chunks);
        json.WriteEndObject();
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

    private static string BackendName(MobileKoumoriBackend backend) => backend switch
    {
        MobileKoumoriBackend.Auto => "auto",
        MobileKoumoriBackend.CoreMl => "coreml",
        MobileKoumoriBackend.CoreMlGpu => "coreml-gpu",
        MobileKoumoriBackend.CoreMlNative => "coreml-native",
        MobileKoumoriBackend.Qnn => "qnn",
        MobileKoumoriBackend.Nnapi => "nnapi",
        _ => "cpu"
    };
}
