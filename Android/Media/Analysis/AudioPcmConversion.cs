using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AegiNext.Mobile.AndroidApp;

internal static class AudioPcmConversion
{
    internal static int FrameCount(int byteCount, int encoding, int channels) => byteCount / (BytesPerSample(encoding) * channels);

    internal static void Mono(ReadOnlySpan<byte> source, Span<float> destination, int encoding, int channels)
    {
        if (encoding == 2 && channels is 1 or 2)
        {
            var samples = MemoryMarshal.Cast<byte, short>(source);
            if (channels == 1)
            {
                for (var index = 0; index < destination.Length; index++)
                {
                    destination[index] = samples[index] / 32768f;
                }
            }
            else
            {
                for (var index = 0; index < destination.Length; index++)
                {
                    destination[index] = (samples[index * 2] + samples[index * 2 + 1]) / 65536f;
                }
            }
            return;
        }
        if (encoding == 4 && channels == 1)
        {
            MemoryMarshal.Cast<byte, float>(source)[..destination.Length].CopyTo(destination);
            for (var index = 0; index < destination.Length; index++)
            {
                if (!float.IsFinite(destination[index]))
                {
                    destination[index] = 0;
                }
            }
            return;
        }
        var stride = BytesPerSample(encoding);
        for (var index = 0; index < destination.Length; index++)
        {
            var total = 0d;
            for (var channel = 0; channel < channels; channel++)
            {
                var sample = Read(source[((index * channels + channel) * stride)..], encoding);
                total += float.IsFinite(sample) ? sample : 0;
            }
            destination[index] = (float)(total / channels);
        }
    }

    private static int BytesPerSample(int encoding) => encoding switch { 3 => 1, 4 or 22 => 4, 21 => 3, _ => 2 };

    private static float Read(ReadOnlySpan<byte> bytes, int encoding) => encoding switch
    {
        3 => (bytes[0] - 128) / 128f,
        4 => BinaryPrimitives.ReadSingleLittleEndian(bytes),
        21 => ((bytes[0] << 8 | bytes[1] << 16 | bytes[2] << 24) >> 8) / 8388608f,
        22 => BinaryPrimitives.ReadInt32LittleEndian(bytes) / 2147483648f,
        _ => BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32768f
    };
}
