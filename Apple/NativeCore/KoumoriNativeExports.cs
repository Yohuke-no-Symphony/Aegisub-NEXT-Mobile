using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace AegiNext.Mobile.Engine;

internal static unsafe class KoumoriNativeExports
{
    private static readonly ConcurrentDictionary<ulong, MobileKoumoriSession> sessions = new();
    private static long lastSession;

    [UnmanagedCallersOnly(EntryPoint = "aegnext_koumori_session_create")]
    internal static int CreateSession(int backend, byte* cacheDirectory, byte* variantDirectory, byte* deviceIdentity,
        int diagnostics, int requireFullOffload,
        delegate* unmanaged<byte*, int, void**, byte*, nuint, int> createEncoder,
        delegate* unmanaged<void*, float*, nuint, float*, nuint, byte*, nuint, int> encode,
        delegate* unmanaged<void*, void> releaseEncoder, ulong* handle)
    {
        if (handle is null)
        {
            return 1;
        }

        *handle = 0;
        try
        {
            var preference = (MobileKoumoriBackend)backend;
            if (!Enum.IsDefined(preference))
            {
                return 1;
            }

            var options = new MobileKoumoriOptions
            {
                Backend = preference,
                CacheDirectory = Marshal.PtrToStringUTF8((nint)cacheDirectory),
                EncoderVariantDirectory = Marshal.PtrToStringUTF8((nint)variantDirectory),
                DeviceIdentity = Marshal.PtrToStringUTF8((nint)deviceIdentity),
                Diagnostics = diagnostics != 0,
                RequireFullEncoderOffload = requireFullOffload != 0,
                ExternalEncoderFactory = createEncoder != null && encode != null && releaseEncoder != null
                    ? path => new NativeKoumoriExternalEncoder(path, diagnostics != 0, createEncoder, encode, releaseEncoder)
                    : null
            };
            var id = checked((ulong)Interlocked.Increment(ref lastSession));
            var session = new MobileKoumoriSession(options);
            if (!sessions.TryAdd(id, session))
            {
                session.Dispose();
                return 1;
            }

            *handle = id;
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_koumori_session_release")]
    internal static void ReleaseSession(ulong handle)
    {
        if (sessions.TryRemove(handle, out var session))
        {
            try
            {
                session.Dispose();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_koumori_session_release_idle")]
    internal static void ReleaseIdle(ulong handle)
    {
        if (sessions.TryGetValue(handle, out var session))
        {
            try
            {
                session.ReleaseIdleAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_koumori_session_analyze")]
    internal static int AnalyzeSession(ulong handle, byte* modelDirectory, byte* pcmPath, long sampleCount, void* context,
        delegate* unmanaged<void*, int> isCancelled, delegate* unmanaged<void*, double, void> progress, NativeBuffer* result)
    {
        if (!sessions.TryGetValue(handle, out var session))
        {
            if (result is not null)
            {
                *result = default;
            }

            return 1;
        }

        return AnalyzeCore(session, modelDirectory, pcmPath, sampleCount, context, isCancelled, progress, result);
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_koumori_analyze")]
    internal static int Analyze(byte* modelDirectory, byte* pcmPath, long sampleCount, void* context,
        delegate* unmanaged<void*, int> isCancelled, delegate* unmanaged<void*, double, void> progress, NativeBuffer* result)
    {
        return AnalyzeCore(null, modelDirectory, pcmPath, sampleCount, context, isCancelled, progress, result);
    }

    private static int AnalyzeCore(MobileKoumoriSession? session, byte* modelDirectory, byte* pcmPath, long sampleCount, void* context,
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
            var pending = session is null ? MobileKoumori.AnalyzeAsync(directory, pcm, sampleCount, callbacks, callbacks.Token)
                : session.AnalyzeAsync(directory, pcm, sampleCount, callbacks, callbacks.Token);
            var prediction = pending.GetAwaiter().GetResult();
            NativeExports.CopyResult(result, prediction);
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
}
