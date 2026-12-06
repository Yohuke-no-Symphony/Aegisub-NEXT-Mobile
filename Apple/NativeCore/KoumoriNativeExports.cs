using System.Runtime.InteropServices;
using System.Text;

namespace AegiNext.Mobile.Engine;

internal static unsafe class KoumoriNativeExports
{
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
            var prediction = MobileKoumori.AnalyzeAsync(directory, pcm, sampleCount, callbacks, callbacks.Token)
                .GetAwaiter().GetResult();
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
