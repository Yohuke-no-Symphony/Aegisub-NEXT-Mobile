using System.Numerics;

namespace AegiNext.Mobile.AndroidApp;

internal readonly record struct AudioPeak(float Minimum, float Maximum)
{
    internal static AudioPeak Silence => new(0, 0);

    internal AudioPeak Merge(AudioPeak other) => new(Math.Min(Minimum, other.Minimum), Math.Max(Maximum, other.Maximum));

    internal static AudioPeak FromSamples(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return Silence;
        }
        // PCM files are sanitized on input; the vector lanes preserve the actual signed extrema.
        var index = 0;
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        if (Vector.IsHardwareAccelerated)
        {
            var low = new Vector<float>(minimum);
            var high = new Vector<float>(maximum);
            for (; index <= samples.Length - Vector<float>.Count; index += Vector<float>.Count)
            {
                var block = new Vector<float>(samples[index..]);
                low = Vector.Min(low, block);
                high = Vector.Max(high, block);
            }
            for (var lane = 0; lane < Vector<float>.Count; lane++)
            {
                minimum = Math.Min(minimum, low[lane]);
                maximum = Math.Max(maximum, high[lane]);
            }
        }
        foreach (var sample in samples[index..])
        {
            minimum = Math.Min(minimum, sample);
            maximum = Math.Max(maximum, sample);
        }
        return new(minimum, maximum);
    }
}
