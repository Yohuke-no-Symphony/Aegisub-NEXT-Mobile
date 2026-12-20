using System.Runtime.InteropServices;

namespace AegiNext.Mobile.AndroidApp;

// Aligns decoder blocks on their source timeline, including gaps and overlapping timestamps.
internal sealed class AudioPcmTimelineWriter
{
    private readonly Stream stream;
    private readonly int outputRate;
    private readonly long sampleCount;
    private long written;
    private int inputRate;
    private long inputEnd;
    private long nextOutput;
    private float lastSample;
    private float[] output = [];

    internal AudioPcmTimelineWriter(Stream stream, int outputRate, long sampleCount)
    {
        this.stream = stream;
        this.outputRate = outputRate;
        this.sampleCount = sampleCount;
        stream.SetLength(checked(sampleCount * sizeof(float)));
    }

    internal bool HasSamples { get; private set; }

    internal void Append(ReadOnlySpan<float> samples, long timestampMicroseconds, int rate)
    {
        if (samples.IsEmpty)
        {
            return;
        }
        var first = checked((long)Math.Round(timestampMicroseconds * (rate / 1_000_000d)));
        var contiguous = inputRate == rate && first == inputEnd;
        if (contiguous)
        {
            first = inputEnd;
        }
        else
        {
            CompleteSegment();
            inputRate = rate;
            nextOutput = Math.Max(written, OutputIndex(first));
        }
        var end = checked(first + samples.Length);
        if (rate == outputRate)
        {
            Write(first, samples);
            nextOutput = end;
        }
        else
        {
            // Keep the final source sample until the next block arrives so interpolation is continuous.
            var available = (long)Math.Floor((end - 1) * ((double)outputRate / rate)) + 1;
            var start = Math.Max(nextOutput, 0);
            var after = Math.Min(sampleCount, available);
            if (after > start)
            {
                var count = checked((int)(after - start));
                if (output.Length < count)
                {
                    output = new float[count];
                }
                for (var index = 0; index < count; index++)
                {
                    var position = (start + index) * ((double)rate / outputRate) - first;
                    var left = (int)Math.Floor(position);
                    var fraction = (float)(position - left);
                    if (left < 0)
                    {
                        var previous = contiguous ? lastSample : samples[0];
                        output[index] = previous + (samples[0] - previous) * fraction;
                    }
                    else
                    {
                        var a = samples[Math.Min(left, samples.Length - 1)];
                        var b = samples[Math.Min(left + 1, samples.Length - 1)];
                        output[index] = a + (b - a) * fraction;
                    }
                }
                Write(start, output.AsSpan(0, count));
            }
            nextOutput = Math.Max(nextOutput, available);
        }
        inputEnd = end;
        lastSample = samples[^1];
    }

    internal void Complete() => CompleteSegment();

    private long OutputIndex(long inputSample) => checked((long)Math.Round(inputSample * ((double)outputRate / inputRate)));

    private void CompleteSegment()
    {
        if (inputRate == 0)
        {
            return;
        }
        var after = Math.Min(sampleCount, OutputIndex(inputEnd));
        var start = Math.Max(nextOutput, Math.Max(0, written));
        if (after <= start)
        {
            return;
        }
        var count = checked((int)(after - start));
        if (output.Length < count)
        {
            output = new float[count];
        }
        output.AsSpan(0, count).Fill(lastSample);
        Write(start, output.AsSpan(0, count));
    }

    private void Write(long start, ReadOnlySpan<float> samples)
    {
        var first = Math.Max(start, Math.Max(0, written));
        var end = Math.Min(sampleCount, checked(start + samples.Length));
        if (end <= first)
        {
            return;
        }
        var position = checked(first * sizeof(float));
        if (stream.Position != position)
        {
            stream.Position = position;
        }
        stream.Write(MemoryMarshal.AsBytes(samples.Slice(checked((int)(first - start)), checked((int)(end - first)))));
        written = end;
        HasSamples = true;
    }
}
