using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Koumori;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Mobile.Engine;

internal sealed class KoumoriEncoderRuntime
{
    private readonly MobileKoumoriOptions options;
    private readonly MobileKoumoriBackend backend;
    private readonly OrtEnv environment;
    private readonly IReadOnlyList<OrtEpDevice> devices;
    private readonly string? cacheDirectory;

    internal KoumoriEncoderRuntime(MobileKoumoriOptions options, MobileKoumoriBackend backend, KoumoriModelIdentity model, KoumoriEncoderVariant? variant)
    {
        this.options = options;
        this.backend = backend;
        environment = OrtEnv.Instance();
        if (backend == MobileKoumoriBackend.Qnn)
        {
            if (!OperatingSystem.IsAndroid() || string.IsNullOrWhiteSpace(options.QnnProviderLibraryPath))
            {
                throw new NotSupportedException("The Android QNN provider is unavailable.");
            }

            KoumoriRuntimeEnvironment.RegisterQnnProvider(environment, options.QnnProviderLibraryPath);
            devices = environment.GetEpDevices().Where(device => device.EpName == "QNNExecutionProvider" &&
                device.HardwareDevice.Type == OrtHardwareDeviceType.NPU).ToArray();
            if (devices.Count == 0)
            {
                throw new NotSupportedException("No QNN NPU device was found.");
            }
        }
        else
        {
            devices = [];
            var provider = backend == MobileKoumoriBackend.Nnapi ? "NnapiExecutionProvider" : "CoreMLExecutionProvider";
            if (backend == MobileKoumoriBackend.Nnapi ? !OperatingSystem.IsAndroid() : !OperatingSystem.IsIOS() && !OperatingSystem.IsMacOS())
            {
                throw new NotSupportedException($"The {provider} is unavailable on this platform.");
            }
            if (!environment.GetAvailableProviders().Contains(provider, StringComparer.OrdinalIgnoreCase))
            {
                throw new NotSupportedException($"The {provider} is unavailable in ONNX Runtime.");
            }
        }

        if (!string.IsNullOrWhiteSpace(options.CacheDirectory))
        {
            var identity = new StringBuilder().Append(model.ManifestSha256).Append('|').Append(model.EncoderSha256)
                .Append('|').Append(variant?.Sha256).Append('|').Append(backend).Append('|').Append(environment.GetVersionString())
                .Append('|').Append(RuntimeInformation.OSDescription).Append('|').Append(RuntimeInformation.ProcessArchitecture)
                .Append('|').Append(options.DeviceIdentity).Append('|').Append(options.RequireFullEncoderOffload);
            AppendLibraryIdentity(identity, options.QnnProviderLibraryPath);
            AppendLibraryIdentity(identity, options.QnnBackendLibraryPath);
            foreach (var device in devices)
            {
                identity.Append('|').Append(device.EpVendor).Append('|').Append(device.HardwareDevice.VendorId)
                    .Append('|').Append(device.HardwareDevice.DeviceId);
            }

            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())));
            cacheDirectory = Path.Combine(options.CacheDirectory, "KoumoriEncoder", digest);
            Directory.CreateDirectory(cacheDirectory);
        }
    }

    internal static MobileKoumoriBackend SelectBackend(MobileKoumoriOptions options)
    {
        if (options.Backend != MobileKoumoriBackend.Auto)
        {
            return options.Backend;
        }

        if (OperatingSystem.IsIOS())
        {
            return MobileKoumoriBackend.CoreMl;
        }

        return OperatingSystem.IsAndroid() ? MobileKoumoriBackend.Qnn : MobileKoumoriBackend.Cpu;
    }

    internal static string VariantBackend(MobileKoumoriBackend backend) => backend switch
    {
        MobileKoumoriBackend.CoreMl or MobileKoumoriBackend.CoreMlGpu => "coreml",
        MobileKoumoriBackend.Qnn => "qnn",
        _ => string.Empty
    };

    internal static bool CanFallback(Exception error) => error is OnnxRuntimeException or IOException or InvalidDataException or
        UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException or
        EntryPointNotFoundException or DllNotFoundException or BadImageFormatException or System.Text.Json.JsonException or KeyNotFoundException;

    private static void AppendLibraryIdentity(StringBuilder identity, string? libraryPath)
    {
        identity.Append('|').Append(libraryPath);
        if (!string.IsNullOrWhiteSpace(libraryPath) && File.Exists(libraryPath))
        {
            using var stream = File.OpenRead(libraryPath);
            identity.Append('|').Append(Convert.ToHexStringLower(SHA256.HashData(stream)));
        }
    }

    internal async Task<KoumoriAnalyzer> LoadAsync(KoumoriModelIdentity model, KoumoriEncoderVariant? variant, CancellationToken token)
    {
        if (backend == MobileKoumoriBackend.Qnn && cacheDirectory is not null)
        {
            return await LoadQnnAsync(model, variant, token).ConfigureAwait(false);
        }

        var coreMlCache = cacheDirectory is not null && backend is MobileKoumoriBackend.CoreMl or MobileKoumoriBackend.CoreMlGpu
            ? Path.Combine(cacheDirectory, "coreml") : null;
        var cached = coreMlCache is not null && Directory.Exists(coreMlCache) && Directory.EnumerateFileSystemEntries(coreMlCache).Any();
        try
        {
            return await LoadModelAsync(model, variant?.Path, variant?.Sha256, null, token).ConfigureAwait(false);
        }
        catch (Exception error) when (cached && !token.IsCancellationRequested && CanFallback(error))
        {
            Directory.Delete(coreMlCache!, true);
            return await LoadModelAsync(model, variant?.Path, variant?.Sha256, null, token).ConfigureAwait(false);
        }
    }

    private async Task<KoumoriAnalyzer> LoadQnnAsync(KoumoriModelIdentity model, KoumoriEncoderVariant? variant, CancellationToken token)
    {
        var context = Path.Combine(cacheDirectory!, "encoder-context.onnx");
        var digest = context + ".sha256";
        if (File.Exists(context) && File.Exists(digest))
        {
            try
            {
                if (variant is not null)
                {
                    await variant.VerifyAsync(token).ConfigureAwait(false);
                }
                var hash = (await File.ReadAllTextAsync(digest, token).ConfigureAwait(false)).Trim();
                return await LoadModelAsync(model, context, hash, null, token).ConfigureAwait(false);
            }
            catch (Exception error) when (!token.IsCancellationRequested && CanFallback(error))
            {
                DeleteCacheFile(context);
                DeleteCacheFile(digest);
            }
        }

        var temporary = Path.Combine(cacheDirectory!, $"encoder-context-{Guid.NewGuid():N}.onnx");
        try
        {
            var analyzer = await LoadModelAsync(model, variant?.Path, variant?.Sha256, temporary, token).ConfigureAwait(false);
            try
            {
                if (File.Exists(temporary))
                {
                    string hash;
                    await using (var stream = File.OpenRead(temporary))
                    {
                        hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
                    }
                    await File.WriteAllTextAsync(temporary + ".sha256", hash, token).ConfigureAwait(false);
                    File.Move(temporary, context, true);
                    File.Move(temporary + ".sha256", digest, true);
                }
            }
            catch (OperationCanceledException)
            {
                await analyzer.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The live session is usable even when the context could not be saved.
            }

            return analyzer;
        }
        catch (Exception error) when (!token.IsCancellationRequested && CanFallback(error))
        {
            return await LoadModelAsync(model, variant?.Path, variant?.Sha256, null, token).ConfigureAwait(false);
        }
        finally
        {
            DeleteCacheFile(temporary);
            DeleteCacheFile(temporary + ".sha256");
        }
    }

    private static void DeleteCacheFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    private Task<KoumoriAnalyzer> LoadModelAsync(KoumoriModelIdentity model, string? encoder, string? digest, string? contextOutput, CancellationToken token)
    {
        return KoumoriAnalyzer.LoadEncoderAsync(model.Directory, encoder, digest, sessionOptions => Configure(sessionOptions, contextOutput), token);
    }

    private void Configure(SessionOptions sessionOptions, string? contextOutput)
    {
        var providerOptions = new Dictionary<string, string>();
        if (options.Diagnostics)
        {
            var directory = cacheDirectory ?? Path.GetTempPath();
            sessionOptions.EnableProfiling = true;
            sessionOptions.ProfileOutputPathPrefix = Path.Combine(directory, $"encoder-{Guid.NewGuid():N}");
            sessionOptions.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_VERBOSE;
        }

        if (options.RequireFullEncoderOffload)
        {
            sessionOptions.AddSessionConfigEntry("session.disable_cpu_ep_fallback", "1");
        }

        switch (backend)
        {
            case MobileKoumoriBackend.CoreMl:
            case MobileKoumoriBackend.CoreMlGpu:
                providerOptions.Add("MLComputeUnits", backend == MobileKoumoriBackend.CoreMl ? "CPUAndNeuralEngine" : "CPUAndGPU");
                providerOptions.Add("ModelFormat", "MLProgram");
                providerOptions.Add("RequireStaticInputShapes", "1");
                if (options.Diagnostics)
                {
                    providerOptions.Add("ProfileComputePlan", "1");
                }
                if (cacheDirectory is not null)
                {
                    providerOptions.Add("ModelCacheDirectory", Path.Combine(cacheDirectory, "coreml"));
                }
                sessionOptions.AppendExecutionProvider("CoreML", providerOptions);
                break;
            case MobileKoumoriBackend.Qnn:
                if (string.IsNullOrWhiteSpace(options.QnnBackendLibraryPath))
                {
                    providerOptions.Add("backend_type", "htp");
                }
                else
                {
                    providerOptions.Add("backend_path", options.QnnBackendLibraryPath);
                }
                providerOptions.Add("enable_htp_fp16_precision", "1");
                if (options.RequireFullEncoderOffload)
                {
                    providerOptions.Add("offload_graph_io_quantization", "0");
                }
                if (options.Diagnostics)
                {
                    providerOptions.Add("profiling_level", "detailed");
                    providerOptions.Add("profiling_file_path", Path.Combine(cacheDirectory ?? Path.GetTempPath(), $"qnn-{Guid.NewGuid():N}.csv"));
                }
                if (contextOutput is not null)
                {
                    sessionOptions.AddSessionConfigEntry("ep.context_enable", "1");
                    sessionOptions.AddSessionConfigEntry("ep.context_embed_mode", "1");
                    sessionOptions.AddSessionConfigEntry("ep.context_file_path", contextOutput);
                }
                sessionOptions.AppendExecutionProvider(environment, devices, providerOptions);
                break;
            case MobileKoumoriBackend.Nnapi:
                if (OperatingSystem.IsAndroid())
                {
                    sessionOptions.AppendExecutionProvider_Nnapi(NnapiFlags.NNAPI_FLAG_CPU_DISABLED);
                }
                else
                {
                    throw new PlatformNotSupportedException("NNAPI is available only on Android.");
                }
                break;
        }
    }
}
