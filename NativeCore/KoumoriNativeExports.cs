using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

internal static unsafe partial class KoumoriNativeExports
{
    private static readonly SemaphoreSlim analysisGate = new(1, 1);

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetEnvironment(string name, string value, int overwrite);

    [UnmanagedCallersOnly(EntryPoint = "aegnext_koumori_analyze")]
    internal static int Analyze(byte* modelDirectory, byte* pcmPath, long sampleCount, void* context,
        delegate* unmanaged<void*, int> isCancelled, delegate* unmanaged<void*, double, void> progress, NativeBuffer* result)
    {
        if (result is null)
        {
            return 1;
        }
        *result = default;
        try
        {
            var directory = Marshal.PtrToStringUTF8((nint)modelDirectory);
            var pcm = Marshal.PtrToStringUTF8((nint)pcmPath);
            ArgumentException.ThrowIfNullOrEmpty(directory);
            ArgumentException.ThrowIfNullOrEmpty(pcm);
            using var callbacks = new KoumoriCallbacks(context, isCancelled, progress);
            using var audio = new KoumoriPcmFile(pcm, sampleCount);
            analysisGate.Wait(callbacks.Token);
            try
            {
                if (SetEnvironment("ORT_DISABLE_TELEMETRY", "1", 1) != 0)
                {
                    throw new InvalidOperationException("Could not disable ONNX Runtime telemetry.");
                }
                using var analyzer = KoumoriAnalyzer.LoadAsync(directory, callbacks.Token).GetAwaiter().GetResult();
                var prediction = analyzer.AnalyzeAsync(audio, progress: callbacks, cancellationToken: callbacks.Token).GetAwaiter().GetResult();
                callbacks.Token.ThrowIfCancellationRequested();
                NativeExports.CopyResult(result, Serialize(prediction).WrittenSpan);
            }
            finally
            {
                analysisGate.Release();
            }
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 2;
        }
        catch (Exception error)
        {
            try
            {
                NativeExports.CopyResult(result, Encoding.UTF8.GetBytes(error.Message));
            }
            catch (OutOfMemoryException)
            {
                return 1;
            }
            return 1;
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
