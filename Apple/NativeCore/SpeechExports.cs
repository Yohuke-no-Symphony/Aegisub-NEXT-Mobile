using System.Runtime.InteropServices;
using System.Text;

namespace AegiNext.Mobile.Engine;

internal static unsafe class SpeechExports
{
    [UnmanagedCallersOnly(EntryPoint = "aegnext_speech_execute")]
    internal static int Execute(byte* root, byte* request, nuint length, void* context,
        delegate* unmanaged<void*, int> isCancelled, delegate* unmanaged<void*, double, void> progress, NativeBuffer* result)
    {
        if (result == null || root == null || request == null)
        {
            return 1;
        }
        *result = default;
        try
        {
            using var callbacks = new KoumoriCallbacks(context, isCancelled, progress);
            var speech = new MobileSpeech(Marshal.PtrToStringUTF8((nint)root)!);
            var message = new ReadOnlySpan<byte>(request, checked((int)length)).ToArray();
            var data = speech.ExecuteAsync(message, callbacks, callbacks.Token).GetAwaiter().GetResult();
            NativeExports.CopyResult(result, data);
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
