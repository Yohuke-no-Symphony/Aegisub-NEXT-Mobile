namespace AegiNext.Mobile.AndroidApp;

internal sealed class AudioAnalysisDetail(long startSample, float[] samples, AudioSpectrum? spectrum)
{
    internal long StartSample { get; } = startSample;
    internal long EndSample => StartSample + samples.Length;
    internal AudioSpectrum? Spectrum { get; } = spectrum;

    internal bool Covers(long start, long end, bool needsSpectrum) => StartSample <= start && EndSample >= end &&
        (!needsSpectrum || Spectrum is not null);

    internal AudioPeak? Peak(double start, double end)
    {
        var first = (long)Math.Floor(start);
        var after = Math.Max(first + 1, (long)Math.Ceiling(end));
        if (first < StartSample || after > EndSample)
        {
            return null;
        }
        return AudioPeak.FromSamples(samples.AsSpan(checked((int)(first - StartSample)), checked((int)(after - first))));
    }
}
