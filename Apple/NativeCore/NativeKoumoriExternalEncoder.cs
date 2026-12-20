using System.Text;
using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

internal sealed unsafe class NativeKoumoriExternalEncoder : IKoumoriExternalEncoder
{
    private const int ERROR_CAPACITY = 2048;
    private readonly delegate* unmanaged<void*, float*, nuint, float*, nuint, byte*, nuint, int> encode;
    private readonly delegate* unmanaged<void*, void> release;
    private nint handle;

    internal NativeKoumoriExternalEncoder(string path, bool diagnostics,
        delegate* unmanaged<byte*, int, void**, byte*, nuint, int> create,
        delegate* unmanaged<void*, float*, nuint, float*, nuint, byte*, nuint, int> encode,
        delegate* unmanaged<void*, void> release)
    {
        this.encode = encode;
        this.release = release;
        var utf8 = Encoding.UTF8.GetBytes(path + '\0');
        Span<byte> error = stackalloc byte[ERROR_CAPACITY];
        error.Clear();
        void* created = null;
        fixed (byte* modelPath = utf8)
        fixed (byte* message = error)
        {
            var status = create(modelPath, diagnostics ? 1 : 0, &created, message, (nuint)error.Length);
            if (status != 0 || created is null)
            {
                if (created is not null)
                {
                    release(created);
                }
                throw new InvalidOperationException(Message(error, "Could not load the native Core ML encoder."));
            }
        }
        handle = (nint)created;
    }

    public void Encode(float[] mel, float[] hidden, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> error = stackalloc byte[ERROR_CAPACITY];
        error.Clear();
        fixed (float* input = mel)
        fixed (float* output = hidden)
        fixed (byte* message = error)
        {
            var status = encode((void*)handle, input, (nuint)mel.Length, output, (nuint)hidden.Length,
                message, (nuint)error.Length);
            cancellationToken.ThrowIfCancellationRequested();
            if (status != 0)
            {
                throw new InvalidOperationException(Message(error, "Native Core ML encoder inference failed."));
            }
        }
    }

    public void Dispose()
    {
        var owned = Interlocked.Exchange(ref handle, 0);
        if (owned != 0)
        {
            release((void*)owned);
        }
    }

    private static string Message(ReadOnlySpan<byte> error, string fallback)
    {
        var end = error.IndexOf((byte)0);
        if (end == 0)
        {
            return fallback;
        }
        return Encoding.UTF8.GetString(end < 0 ? error : error[..end]);
    }
}
