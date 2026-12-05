using System.Runtime.InteropServices;
using AegiNext.Koumori;
using Microsoft.Win32.SafeHandles;

namespace AegiNext.Mobile.Engine;

internal sealed class KoumoriPcmFile : IKoumoriAudioSource, IDisposable
{
    private readonly SafeFileHandle handle;

    internal KoumoriPcmFile(string path, long sampleCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sampleCount);
        var expectedLength = checked(sampleCount * sizeof(float));
        handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (RandomAccess.GetLength(handle) != expectedLength)
            {
                throw new InvalidDataException("The analysis PCM file has an unexpected length.");
            }
        }
        catch
        {
            handle.Dispose();
            throw;
        }
        SampleCount = sampleCount;
    }

    public long SampleCount { get; }

    /// <inheritdoc />
    public ValueTask<int> ReadAsync(long startSample, Memory<float> destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(startSample);
        if (startSample >= SampleCount)
        {
            return ValueTask.FromResult(0);
        }
        var count = (int)Math.Min(SampleCount - startSample, destination.Length);
        var bytes = MemoryMarshal.AsBytes(destination.Span[..count]);
        var position = checked(startSample * sizeof(float));
        while (!bytes.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = RandomAccess.Read(handle, bytes, position);
            if (read == 0)
            {
                throw new EndOfStreamException("The analysis PCM file changed while reading.");
            }
            bytes = bytes[read..];
            position += read;
        }
        return ValueTask.FromResult(count);
    }

    /// <inheritdoc />
    public void Dispose() => handle.Dispose();
}
