using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AegiNext.Speech;
using static AegiNext.Mobile.Engine.SpeechNative;

namespace AegiNext.Mobile.Engine;

internal sealed unsafe class SpeechRuntime(CancellationToken token, SpeakerAnalysisModels? models = null)
    : ISpeakerRuntime, IVoxLockRuntime, IDisposable
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private readonly List<SpeakerActivityInterval> activities = [];
    private readonly List<SpeechSegment> segments = [];
    private nint encoder;
    private nint diarizer;
    private nint vox;
    private nint whisper;
    private Action<int, int>? progress;
    private Exception? callbackError;

    public IVoxLockRuntime? VoxLock
    {
        get
        {
            if (models?.VoxLockEnrollPath is not { } enroll || models.VoxLockChunkPath is not { } chunk)
            {
                return null;
            }
            if (vox == 0)
            {
                vox = Open(an_vox_open(enroll, chunk), "VoxLock");
            }
            return this;
        }
    }

    private static nint Open(nint handle, string name) =>
        handle != 0 ? handle : throw new InvalidDataException($"Cannot initialize {name}.");

    public bool Enroll(float[] reference)
    {
        token.ThrowIfCancellationRequested();
        fixed (float* pcm = reference)
        {
            return an_enroll(vox, pcm, reference.Length) == 0;
        }
    }

    public float[] Isolate(float[] mixture)
    {
        token.ThrowIfCancellationRequested();
        var result = new float[mixture.Length];
        fixed (float* pcm = mixture, output = result)
        {
            if (an_isolate(vox, pcm, mixture.Length, output) != 0)
            {
                throw new InvalidDataException("VoxLock returned audio outside the requested sample grid.");
            }
        }
        return result;
    }

    public float[]? Embed(float[] samples) => Encode(samples, models!.EmbeddingPath);

    internal float[]? Encode(float[] samples, string model)
    {
        token.ThrowIfCancellationRequested();
        if (samples.Length < RATE / 2 || samples.Sum(v => (double)v * v) / samples.Length <= 1e-6)
        {
            return null;
        }
        if (encoder == 0)
        {
            encoder = Open(an_encoder_open(model), "sherpa-onnx embedding");
        }
        var vector = new float[an_embed(encoder, null, 0, null)];
        fixed (float* pcm = samples, output = vector)
        {
            var length = an_embed(encoder, pcm, samples.Length, output);
            return length > 0 && length == vector.Length && SpeakerAcousticProfile.Normalize(vector) ? vector : null;
        }
    }

    internal bool OpenWhisper(string model, string device)
    {
        token.ThrowIfCancellationRequested();
        whisper = Open(an_whisper_open(model, device switch { "gpu" => 1, "coreml" => 2, _ => 0 }), $"Whisper {device}");
        return an_multilingual(whisper) == 0;
    }

    internal IReadOnlyList<SpeechSegment> Transcribe(float[] samples, string language, Action<int, int> report)
    {
        token.ThrowIfCancellationRequested();
        progress = report;
        segments.Clear();
        var handle = GCHandle.Alloc(this);
        try
        {
            fixed (float* pcm = samples)
            {
                Check(an_transcribe(whisper, pcm, samples.Length, language, GCHandle.ToIntPtr(handle), &Progress, &Text));
            }
            return segments.ToArray();
        }
        finally
        {
            handle.Free();
        }
    }

    public IReadOnlyList<SpeakerActivityInterval> Segment(float[] samples, Action<int, int>? progress)
    {
        token.ThrowIfCancellationRequested();
        this.progress = progress;
        activities.Clear();
        if (diarizer == 0)
        {
            diarizer = Open(an_diarizer_open(models!.SegmentationPath, models.EmbeddingPath), "sherpa-onnx diarization");
        }
        var handle = GCHandle.Alloc(this);
        try
        {
            fixed (float* pcm = samples)
            {
                Check(an_segment(diarizer, pcm, samples.Length, GCHandle.ToIntPtr(handle), &Progress, &Activity));
            }
            return activities.ToArray();
        }
        finally
        {
            handle.Free();
        }
    }

    private void Check(int status)
    {
        token.ThrowIfCancellationRequested();
        if (callbackError is not null)
        {
            throw new InvalidOperationException(callbackError.Message, callbackError);
        }
        if (status != 0)
        {
            throw new InvalidDataException(status == -2 ? "Unsupported Whisper language." : "Speech inference failed.");
        }
    }

    private static SpeechRuntime Owner(nint state) => (SpeechRuntime)GCHandle.FromIntPtr(state).Target!;
    private bool Cancelled => token.IsCancellationRequested || callbackError is not null;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Progress(nint state, int done, int total)
    {
        var owner = Owner(state);
        try
        {
            if (total > 0 && !owner.Cancelled)
            {
                owner.progress?.Invoke(done, total);
            }
        }
        catch (Exception error)
        {
            owner.callbackError = error;
        }
        return owner.Cancelled ? 1 : 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Activity(nint state, int speaker, float start, float end, float confidence)
    {
        var owner = Owner(state);
        try
        {
            owner.activities.Add(new(speaker, (long)Math.Round(start * RATE), (long)Math.Round(end * RATE), confidence));
        }
        catch (Exception error)
        {
            owner.callbackError = error;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Text(nint state, long start, long end, nint text)
    {
        var owner = Owner(state);
        try
        {
            var value = Marshal.PtrToStringUTF8(text)?.Trim();
            if (!string.IsNullOrEmpty(value) && end > start)
            {
                owner.segments.Add(new(checked(start * 10000), checked(end * 10000), value));
            }
        }
        catch (Exception error)
        {
            owner.callbackError = error;
        }
    }

    public void Dispose()
    {
        if (encoder != 0)
        {
            an_encoder_close(encoder);
            encoder = 0;
        }
        if (diarizer != 0)
        {
            an_diarizer_close(diarizer);
            diarizer = 0;
        }
        if (vox != 0)
        {
            an_vox_close(vox);
            vox = 0;
        }
        if (whisper != 0)
        {
            an_whisper_close(whisper);
            whisper = 0;
        }
    }
}
