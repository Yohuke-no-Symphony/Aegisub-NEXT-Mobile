namespace AegiNext.Mobile.AndroidApp;

internal sealed class AudioWaveform
{
    private readonly AudioPeak[][] levels;
    internal long BucketSamples { get; }
    internal long SampleCount { get; }

    private AudioWaveform(long sampleCount, long bucket, AudioPeak[] peaks, CancellationToken token)
    {
        SampleCount = sampleCount;
        BucketSamples = bucket;
        var pyramid = new List<AudioPeak[]> { peaks };
        while (pyramid[^1].Length > 1)
        {
            token.ThrowIfCancellationRequested();
            var previous = pyramid[^1];
            var next = new AudioPeak[(previous.Length + 1) / 2];
            for (var index = 0; index < next.Length; index++)
            {
                if ((index & 4095) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
                var left = index * 2;
                next[index] = left + 1 < previous.Length ? previous[left].Merge(previous[left + 1]) : previous[left];
            }
            pyramid.Add(next);
        }
        levels = pyramid.ToArray();
    }

    internal static AudioWaveform Build(string pcm, long sampleCount, AudioAnalysisRecipe recipe, Action<double> progress, CancellationToken token)
    {
        var bucket = BucketFor(sampleCount, recipe.WaveformBaseSamples);
        var peaks = new AudioPeak[checked((int)CeilingDivide(sampleCount, bucket))];
        // All supported buckets are powers of two; sequential blocks carry unfinished buckets forward.
        var buffer = new float[65536];
        using var stream = File.OpenRead(pcm);
        long offset = 0;
        var index = 0;
        var lastProgress = 0d;
        var pending = new AudioPeak(float.PositiveInfinity, float.NegativeInfinity);
        while (offset < sampleCount)
        {
            token.ThrowIfCancellationRequested();
            var length = (int)Math.Min(buffer.Length, sampleCount - offset);
            AudioPcmFile.Read(stream, offset, buffer.AsSpan(0, length));
            var position = 0;
            while (position < length)
            {
                var boundary = Math.Min(sampleCount, (index + 1L) * bucket);
                var count = (int)Math.Min(length - position, boundary - (offset + position));
                pending = pending.Merge(AudioPeak.FromSamples(buffer.AsSpan(position, count)));
                position += count;
                if (offset + position == boundary)
                {
                    peaks[index++] = pending;
                    pending = new(float.PositiveInfinity, float.NegativeInfinity);
                }
            }
            offset += length;
            var fraction = (double)offset / sampleCount;
            if (fraction - lastProgress >= .01 || fraction == 1)
            {
                progress(fraction);
                lastProgress = fraction;
            }
        }
        token.ThrowIfCancellationRequested();
        return new(sampleCount, bucket, peaks, token);
    }

    internal static long BucketFor(long sampleCount, int baseSamples)
    {
        const int BUDGET = 8 * 1024 * 1024;
        var bucket = (long)baseSamples;
        while (CeilingDivide(sampleCount, bucket) > BUDGET / (2 * sizeof(float)))
        {
            bucket *= 2;
        }
        return bucket;
    }

    internal AudioPeak Peak(double startSample, double endSample)
    {
        if (endSample <= 0 || startSample >= SampleCount || startSample >= endSample || levels[0].Length == 0)
        {
            return AudioPeak.Silence;
        }
        var level = Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(1, (endSample - startSample) / BucketSamples))), 0, levels.Length - 1);
        var peaks = levels[level];
        var stride = BucketSamples * (1L << level);
        var first = (int)Math.Clamp(Math.Floor(startSample / stride), 0, peaks.Length - 1);
        var end = (int)Math.Clamp(Math.Ceiling(endSample / stride), first + 1, peaks.Length);
        var result = peaks[first];
        while (++first < end)
        {
            result = result.Merge(peaks[first]);
        }
        return result;
    }

    internal long? EnergyBoundary(double sample, double tolerance)
    {
        var peaks = levels[0];
        if (peaks.Length < 2 || tolerance < BucketSamples / 2d)
        {
            return null;
        }
        var first = (int)Math.Clamp(Math.Ceiling((sample - tolerance) / BucketSamples), 1, peaks.Length);
        var last = (int)Math.Clamp(Math.Floor((sample + tolerance) / BucketSamples), 0, peaks.Length - 1);
        const float THRESHOLD = .035f;
        long? result = null;
        var distance = double.PositiveInfinity;
        for (var index = first; index <= last; index++)
        {
            var left = peaks[index - 1];
            var right = peaks[index];
            var previous = Math.Max(Math.Abs(left.Minimum), Math.Abs(left.Maximum));
            var current = Math.Max(Math.Abs(right.Minimum), Math.Abs(right.Maximum));
            var boundary = index * BucketSamples;
            if ((previous < THRESHOLD) != (current < THRESHOLD) && Math.Abs(previous - current) >= THRESHOLD / 2)
            {
                var candidate = Math.Abs(boundary - sample);
                if (candidate < distance)
                {
                    result = boundary;
                    distance = candidate;
                }
            }
        }
        return result;
    }

    internal static long CeilingDivide(long value, long divisor) => value / divisor + (value % divisor == 0 ? 0 : 1);
}
