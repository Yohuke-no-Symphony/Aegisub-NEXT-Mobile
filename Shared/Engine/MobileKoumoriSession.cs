using System.Diagnostics;
using AegiNext.Koumori;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Mobile.Engine;

/// <summary>Owns and reuses a verified Koumori analyzer for a mobile workbench.</summary>
public sealed class MobileKoumoriSession : IDisposable, IAsyncDisposable
{
    private static readonly SemaphoreSlim analysisGate = new(1, 1);
    private static MobileKoumoriSession? residentOwner;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileKoumoriOptions options;
    private KoumoriAnalyzer? analyzer;
    private string? loadedStamp;
    private string? fallbackReason;
    private string? encoderVariant;
    private MobileKoumoriBackend backend;
    private bool profilePending;
    private int disposed;

    public MobileKoumoriSession(MobileKoumoriOptions? options = null)
    {
        this.options = options ?? new MobileKoumoriOptions();
    }

    /// <summary>Analyzes a complete mono 16 kHz Float32 PCM file using the current model.</summary>
    public async Task<byte[]> AnalyzeAsync(string modelDirectory, string pcmPath, long sampleCount,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default, string? encoderVariantDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelDirectory);
        ArgumentException.ThrowIfNullOrEmpty(pcmPath);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = linked.Token;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await analysisGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                using var audio = new KoumoriPcmFile(pcmPath, sampleCount);
                var requested = KoumoriEncoderRuntime.SelectBackend(options);
                var model = await KoumoriModelIdentity.ReadAsync(modelDirectory, token).ConfigureAwait(false);
                var loaded = Stopwatch.GetTimestamp();
                await AcquireResidentModelAsync().ConfigureAwait(false);
                var reused = await PrepareAnalyzerAsync(model, requested, encoderVariantDirectory, token).ConfigureAwait(false);
                var modelLoad = Stopwatch.GetElapsedTime(loaded).TotalMilliseconds;
                KoumoriAnalysisResult prediction;
                try
                {
                    prediction = await RunAsync(audio, progress, token).ConfigureAwait(false);
                }
                catch (Exception error) when (backend != MobileKoumoriBackend.Cpu && !token.IsCancellationRequested &&
                    KoumoriEncoderRuntime.CanFallback(error))
                {
                    // Discard the accelerated run and restart from the original PCM and model.
                    var failedBackend = backend;
                    await ReleaseAnalyzerAsync().ConfigureAwait(false);
                    fallbackReason = $"{failedBackend} analysis failed: {error.Message}";
                    loaded = Stopwatch.GetTimestamp();
                    analyzer = await KoumoriAnalyzer.LoadAsync(model.Directory, token).ConfigureAwait(false);
                    backend = MobileKoumoriBackend.Cpu;
                    encoderVariant = null;
                    modelLoad += Stopwatch.GetElapsedTime(loaded).TotalMilliseconds;
                    reused = false;
                    progress?.Report(0);
                    prediction = await RunAsync(audio, progress, token).ConfigureAwait(false);
                }

                token.ThrowIfCancellationRequested();
                var profile = FinishProfile();
                return MobileKoumori.Serialize(prediction, backend, requested, fallbackReason, encoderVariant, profile,
                    modelLoad, reused, analyzer!.LastMetrics).WrittenSpan.ToArray();
            }
            finally
            {
                if (ReferenceEquals(residentOwner, this) && analyzer is null)
                {
                    residentOwner = null;
                }
                analysisGate.Release();
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async ValueTask AcquireResidentModelAsync()
    {
        if (ReferenceEquals(residentOwner, this))
        {
            return;
        }

        var previous = residentOwner;
        residentOwner = null;
        if (previous is not null)
        {
            // The process gate guarantees the previous owner is not running inference.
            await previous.ReleaseAnalyzerAsync().ConfigureAwait(false);
        }

        residentOwner = this;
    }

    private async Task<bool> PrepareAnalyzerAsync(KoumoriModelIdentity model, MobileKoumoriBackend requested, string? variantDirectory, CancellationToken token)
    {
        var variantBackend = KoumoriEncoderRuntime.VariantBackend(requested);
        KoumoriEncoderVariant? variant = null;
        string? unavailable = null;
        if (variantBackend.Length != 0)
        {
            try
            {
                variant = await KoumoriEncoderVariant.ReadAsync(variantDirectory ?? options.EncoderVariantDirectory ?? Path.Combine(model.Directory, "Variants"),
                    variantBackend, model, token).ConfigureAwait(false);
            }
            catch (Exception error) when (!token.IsCancellationRequested && KoumoriEncoderRuntime.CanFallback(error))
            {
                unavailable = error.Message;
            }
        }
        if (requested == MobileKoumoriBackend.CoreMl && options.Backend == MobileKoumoriBackend.Auto && !options.Diagnostics &&
            variant?.Precision is not ("fp16" or "mixed-fp16"))
        {
            unavailable ??= "No compatible Core ML half-precision encoder variant is installed.";
        }

        var stamp = $"{model.Stamp}|{requested}|{variant?.Stamp}|{unavailable}";
        if (analyzer is not null && stamp == loadedStamp)
        {
            return true;
        }

        await ReleaseAnalyzerAsync().ConfigureAwait(false);
        loadedStamp = stamp;
        fallbackReason = unavailable;
        backend = MobileKoumoriBackend.Cpu;
        encoderVariant = null;
        KoumoriRuntimeEnvironment.DisableTelemetry();
        OrtEnv.Instance().DisableTelemetryEvents();
        if (requested != MobileKoumoriBackend.Cpu && unavailable is null)
        {
            try
            {
                var runtime = new KoumoriEncoderRuntime(options, requested, model, variant);
                analyzer = await runtime.LoadAsync(model, variant, token).ConfigureAwait(false);
                backend = requested;
                encoderVariant = variant?.Precision ?? "fp32";
                profilePending = options.Diagnostics;
            }
            catch (Exception error) when (!token.IsCancellationRequested && KoumoriEncoderRuntime.CanFallback(error))
            {
                fallbackReason = $"{requested} initialization failed: {error.Message}";
            }
        }

        analyzer ??= await KoumoriAnalyzer.LoadAsync(model.Directory, token).ConfigureAwait(false);
        return false;
    }

    private Task<KoumoriAnalysisResult> RunAsync(KoumoriPcmFile audio, IProgress<double>? progress, CancellationToken token)
    {
        return analyzer!.AnalyzeAsync(audio, progress: progress is null ? null : new KoumoriProgress(progress), cancellationToken: token);
    }

    private string? FinishProfile()
    {
        if (!profilePending)
        {
            return null;
        }

        profilePending = false;
        try
        {
            return analyzer!.EndEncoderProfiling();
        }
        catch (OnnxRuntimeException)
        {
            return null;
        }
    }

    private async ValueTask ReleaseAnalyzerAsync()
    {
        if (analyzer is not null)
        {
            FinishProfile();
            var previous = analyzer;
            analyzer = null;
            await previous.DisposeAsync().ConfigureAwait(false);
        }

        profilePending = false;
    }

    /// <summary>Releases this owner's cached model after any current analysis finishes.</summary>
    public async ValueTask ReleaseIdleAsync()
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return;
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await analysisGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await ReleaseResidentModelAsync().ConfigureAwait(false);
            }
            finally
            {
                analysisGate.Release();
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async ValueTask ReleaseResidentModelAsync()
    {
        if (ReferenceEquals(residentOwner, this))
        {
            residentOwner = null;
        }
        await ReleaseAnalyzerAsync().ConfigureAwait(false);
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        await lifetime.CancelAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await analysisGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await ReleaseResidentModelAsync().ConfigureAwait(false);
            }
            finally
            {
                analysisGate.Release();
            }
        }
        finally
        {
            gate.Release();
            lifetime.Dispose();
        }
    }
}
