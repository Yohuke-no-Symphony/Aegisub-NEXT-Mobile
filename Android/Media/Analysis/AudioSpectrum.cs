namespace AegiNext.Mobile.AndroidApp;

internal sealed class AudioSpectrum
{
    private readonly byte[][] levels;
    private readonly long sampleCount;
    private readonly long startSample;
    internal int Rows { get; }
    internal long FinestColumnSamples { get; }
    internal long ColumnSamples { get; }

    private AudioSpectrum(long start, long count, int rows, long finest, long reduction, byte[] basis, CancellationToken token)
    {
        startSample = start;
        sampleCount = count;
        Rows = rows;
        FinestColumnSamples = finest;
        ColumnSamples = finest * reduction;
        var pyramid = new List<byte[]> { basis };
        while (pyramid[^1].Length > rows)
        {
            token.ThrowIfCancellationRequested();
            var previous = pyramid[^1];
            var oldColumns = previous.Length / rows;
            var columns = (oldColumns + 1) / 2;
            var next = new byte[columns * rows];
            for (var index = 0; index < columns; index++)
            {
                if ((index & 255) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
                var left = index * 2 * rows;
                var right = Math.Min(index * 2 + 1, oldColumns - 1) * rows;
                for (var row = 0; row < rows; row++)
                {
                    next[index * rows + row] = Math.Max(previous[left + row], previous[right + row]);
                }
            }
            pyramid.Add(next);
        }
        levels = pyramid.ToArray();
    }

    internal static AudioSpectrum Build(string pcm, long start, long count, AudioAnalysisRecipe recipe, bool detail,
        Action<double> progress, CancellationToken token)
    {
        var stride = recipe.HopSize * recipe.Decimation;
        var total = AudioWaveform.CeilingDivide(count, stride);
        var reduction = detail ? 1 : ReductionFor(total, recipe.FrequencyBins);
        var columns = AudioWaveform.CeilingDivide(total, reduction);
        var output = new byte[checked((int)(columns * recipe.FrequencyBins))];
        var transform = new AudioSpectrumTransform(recipe);
        var filter = AudioPcmFile.DecimationFilter(recipe.SpectrumSampleRate);
        const int FRAMES_PER_BLOCK = 32;
        var converted = new float[recipe.FftSize + (FRAMES_PER_BLOCK - 1) * recipe.HopSize];
        var raw = new float[(converted.Length - 1) * recipe.Decimation + filter.Length];
        var column = new byte[recipe.FrequencyBins];
        using var stream = File.OpenRead(pcm);
        var lastProgress = 0d;
        for (long frame = 0; frame < total; frame += FRAMES_PER_BLOCK)
        {
            token.ThrowIfCancellationRequested();
            var frames = (int)Math.Min(FRAMES_PER_BLOCK, total - frame);
            var length = recipe.FftSize + (frames - 1) * recipe.HopSize;
            var readStart = start + (frame * recipe.HopSize - recipe.FftSize / 2) * recipe.Decimation - AudioPcmFile.FILTER_HALF;
            AudioPcmFile.Read(stream, readStart, raw.AsSpan(0, (length - 1) * recipe.Decimation + filter.Length));
            for (var index = 0; index < length; index++)
            {
                converted[index] = AudioPcmFile.FilterSample(raw, index * recipe.Decimation, filter);
            }
            for (var frameIndex = 0; frameIndex < frames; frameIndex++)
            {
                transform.ReadColumn(converted.AsSpan(frameIndex * recipe.HopSize, recipe.FftSize), column);
                var destination = output.AsSpan(checked((int)((frame + frameIndex) / reduction * recipe.FrequencyBins)), recipe.FrequencyBins);
                for (var row = 0; row < destination.Length; row++)
                {
                    destination[row] = Math.Max(destination[row], column[row]);
                }
            }
            var fraction = (double)(frame + frames) / total;
            if (fraction - lastProgress >= .01 || fraction == 1)
            {
                progress(fraction);
                lastProgress = fraction;
            }
        }
        token.ThrowIfCancellationRequested();
        return new(start, count, recipe.FrequencyBins, stride, reduction, output, token);
    }

    internal static long ReductionFor(long columns, int rows)
    {
        const int BUDGET = 16 * 1024 * 1024;
        var reduction = 1L;
        while (AudioWaveform.CeilingDivide(columns, reduction) > BUDGET / rows)
        {
            reduction *= 2;
        }
        return reduction;
    }

    internal void CopyColumn(double sample, double samplesPerPixel, Span<byte> destination)
    {
        var local = sample - startSample;
        if (local < 0 || local >= sampleCount)
        {
            destination.Clear();
            return;
        }
        var level = Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(1, samplesPerPixel / ColumnSamples))), 0, levels.Length - 1);
        var data = levels[level];
        var column = (long)Math.Floor(local / (ColumnSamples * (1L << level)));
        data.AsSpan(checked((int)(column * Rows)), Rows).CopyTo(destination);
    }
}
