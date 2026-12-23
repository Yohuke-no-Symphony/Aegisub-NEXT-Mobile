using System.Numerics;
using System.Runtime.InteropServices;

namespace AegiNext.Mobile.AndroidApp;

internal static class AudioPcmFile
{
    internal const int GRAPH_SAMPLE_RATE = 48000;
    internal const int TIMING_SAMPLE_RATE = 16000;
    internal const int FILTER_HALF = 31;

    internal static long WaveSamples(double duration) => checked((long)Math.Ceiling(duration * GRAPH_SAMPLE_RATE));

    internal static long TimingSamples(double duration) => checked((long)Math.Round(duration * TIMING_SAMPLE_RATE));

    internal static void Read(FileStream stream, long first, Span<float> output)
    {
        var frames = stream.Length / sizeof(float);
        var start = Math.Clamp(first, 0, frames);
        var end = Math.Clamp(checked(first + output.Length), 0, frames);
        if (end <= start)
        {
            output.Clear();
            return;
        }
        var skip = checked((int)(start - first));
        output[..skip].Clear();
        var data = output.Slice(skip, checked((int)(end - start)));
        stream.Position = start * sizeof(float);
        stream.ReadExactly(MemoryMarshal.AsBytes(data));
        output[(skip + data.Length)..].Clear();
    }

    internal static float[] DecimationFilter(int sampleRate)
    {
        var values = new double[FILTER_HALF * 2 + 1];
        var cutoff = .875 * sampleRate / (2d * GRAPH_SAMPLE_RATE);
        for (var i = 0; i < values.Length; i++)
        {
            var distance = i - FILTER_HALF;
            var sinc = distance == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * distance) / (Math.PI * distance);
            values[i] = sinc * (.54 - .46 * Math.Cos(2 * Math.PI * i / (values.Length - 1)));
        }
        var sum = values.Sum();
        return values.Select(value => (float)(value / sum)).ToArray();
    }

    internal static float FilterSample(float[] samples, int offset, float[] filter)
    {
        var index = 0;
        var sum = 0f;
        if (Vector.IsHardwareAccelerated)
        {
            var vector = Vector<float>.Zero;
            for (; index + Vector<float>.Count <= filter.Length; index += Vector<float>.Count)
            {
                vector += new Vector<float>(samples, offset + index) * new Vector<float>(filter, index);
            }
            sum = Vector.Sum(vector);
        }
        for (; index < filter.Length; index++)
        {
            sum += samples[offset + index] * filter[index];
        }
        return sum;
    }

    internal static void WriteTimingInput(string source, string target, long samples, Action<double> progress, CancellationToken token,
        long firstSample = 0)
    {
        using var input = File.OpenRead(source);
        using var output = File.Create(target);
        const int BLOCK = 8192;
        const int DECIMATION = GRAPH_SAMPLE_RATE / TIMING_SAMPLE_RATE;
        var filter = DecimationFilter(TIMING_SAMPLE_RATE);
        var raw = new float[(BLOCK - 1) * DECIMATION + filter.Length];
        var pcm = new float[BLOCK];
        var lastProgress = 0d;
        for (long start = 0; start < samples; start += BLOCK)
        {
            token.ThrowIfCancellationRequested();
            var count = (int)Math.Min(BLOCK, samples - start);
            Read(input, checked((start + firstSample) * DECIMATION - FILTER_HALF), raw.AsSpan(0, (count - 1) * DECIMATION + filter.Length));
            for (var index = 0; index < count; index++)
            {
                pcm[index] = FilterSample(raw, index * DECIMATION, filter);
            }
            output.Write(MemoryMarshal.AsBytes(pcm.AsSpan(0, count)));
            var fraction = (double)(start + count) / samples;
            if (fraction - lastProgress >= .01 || fraction == 1)
            {
                progress(fraction);
                lastProgress = fraction;
            }
        }
    }
}
