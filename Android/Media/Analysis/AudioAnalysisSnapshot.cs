namespace AegiNext.Mobile.AndroidApp;

internal sealed record AudioAnalysisSnapshot(string Pcm, long SampleCount, AudioAnalysisRecipe Recipe, AudioWaveform Waveform,
    AudioSpectrum? Spectrum = null)
{
    internal bool NeedsDetail(double start, double end, int width, bool wave, bool spectrum)
    {
        var pixelSamples = (end - start) / width;
        return end - start <= 30 * AudioPcmFile.GRAPH_SAMPLE_RATE &&
               (wave && pixelSamples < Waveform.BucketSamples || NeedsSpectrumDetail(pixelSamples, spectrum));
    }

    internal bool NeedsSpectrumDetail(double samplesPerPixel, bool spectrum) => spectrum && Spectrum is { } basis &&
        basis.ColumnSamples > basis.FinestColumnSamples && samplesPerPixel < basis.ColumnSamples;

    internal AudioAnalysisDetail BuildDetail(long first, long end, bool spectrum, CancellationToken token)
    {
        const int BUFFER = AudioPcmFile.GRAPH_SAMPLE_RATE * 2;
        var start = Math.Max(0, (first / BUFFER - 1) * BUFFER);
        var last = Math.Min(SampleCount, (end / BUFFER + 2) * BUFFER);
        // Preserve the full spectrum's source-aligned FFT grid when zooming into a subrange.
        if (spectrum)
        {
            var stride = Recipe.HopSize * Recipe.Decimation;
            start -= start % stride;
        }
        var samples = new float[checked((int)(last - start))];
        token.ThrowIfCancellationRequested();
        using (var stream = File.OpenRead(Pcm))
        {
            AudioPcmFile.Read(stream, start, samples);
        }
        token.ThrowIfCancellationRequested();
        var levels = spectrum ? AudioSpectrum.Build(Pcm, start, samples.Length, Recipe, true, _ => { }, token) : null;
        return new(start, samples, levels);
    }

    internal AudioGraphData Project(double start, double end, int width, bool wave, bool spectrum, AudioAnalysisDetail? detail,
        CancellationToken token)
    {
        var peaks = wave ? new AudioPeak[width] : null;
        var frequencyRows = Spectrum?.Rows ?? 0;
        var levels = spectrum && Spectrum is not null ? new byte[checked(width * frequencyRows)] : null;
        var samplesPerPixel = (end - start) / width;
        for (var column = 0; column < width; column++)
        {
            if ((column & 63) == 0)
            {
                token.ThrowIfCancellationRequested();
            }
            var left = start + column * samplesPerPixel;
            var right = start + (column + 1) * samplesPerPixel;
            if (peaks is not null)
            {
                peaks[column] = detail?.Peak(left, right) ?? Waveform.Peak(left, right);
            }
            if (levels is not null)
            {
                var destination = levels.AsSpan(column * frequencyRows, frequencyRows);
                var basis = detail is { Spectrum: { } local } && left >= detail.StartSample && left < detail.EndSample ? local : Spectrum!;
                basis.CopyColumn(left, samplesPerPixel, destination);
            }
        }
        return new(width, peaks, levels, frequencyRows);
    }
}
