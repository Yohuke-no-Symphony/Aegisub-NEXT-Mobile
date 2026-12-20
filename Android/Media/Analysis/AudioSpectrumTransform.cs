namespace AegiNext.Mobile.AndroidApp;

internal sealed class AudioSpectrumTransform
{
    private readonly float[] real;
    private readonly float[] imaginary;
    private readonly float[] window;
    private readonly int[] reversed;
    private readonly float[] cosine;
    private readonly float[] sine;
    private readonly int[] rows;
    private readonly float[] powers;
    private readonly float minimumDb;
    private readonly float decibelScale;

    internal AudioSpectrumTransform(AudioAnalysisRecipe recipe)
    {
        var count = recipe.FftSize;
        real = new float[count];
        imaginary = new float[count];
        window = new float[count];
        reversed = new int[count];
        cosine = new float[count / 2];
        sine = new float[count / 2];
        rows = new int[count / 2 + 1];
        powers = new float[recipe.FrequencyBins];
        minimumDb = (float)recipe.MinimumDecibels;
        decibelScale = (float)(255 / (recipe.MaximumDecibels - recipe.MinimumDecibels));
        var bits = System.Numerics.BitOperations.Log2((uint)count);
        for (var index = 0; index < count; index++)
        {
            var phase = 2 * Math.PI * index / (count - 1);
            window[index] = (float)(recipe.Window switch
            {
                1 => .54 - .46 * Math.Cos(phase),
                2 => .42 - .5 * Math.Cos(phase) + .08 * Math.Cos(2 * phase),
                _ => .5 - .5 * Math.Cos(phase)
            });
            var value = index;
            for (var bit = 0; bit < bits; bit++)
            {
                reversed[index] = (reversed[index] << 1) | (value & 1);
                value >>= 1;
            }
        }
        for (var index = 0; index < cosine.Length; index++)
        {
            var phase = -2 * Math.PI * index / count;
            cosine[index] = (float)Math.Cos(phase);
            sine[index] = (float)Math.Sin(phase);
        }
        var span = Math.Log(recipe.MaximumFrequency / recipe.MinimumFrequency);
        for (var index = 1; index < rows.Length; index++)
        {
            var hz = (double)index * recipe.SpectrumSampleRate / count;
            rows[index] = hz > recipe.MaximumFrequency ? -1 : Math.Min(powers.Length - 1,
                (int)(Math.Log(Math.Max(hz, recipe.MinimumFrequency) / recipe.MinimumFrequency) / span * powers.Length));
        }
    }

    internal void ReadColumn(ReadOnlySpan<float> samples, Span<byte> column)
    {
        var count = real.Length;
        for (var index = 0; index < count; index++)
        {
            real[reversed[index]] = samples[index] * window[index];
        }
        Array.Clear(imaginary);
        for (var size = 2; size <= count; size *= 2)
        {
            var half = size / 2;
            var step = count / size;
            for (var start = 0; start < count; start += size)
            {
                for (var index = 0; index < half; index++)
                {
                    var left = start + index;
                    var right = left + half;
                    var factor = index * step;
                    var oddReal = real[right] * cosine[factor] - imaginary[right] * sine[factor];
                    var oddImaginary = real[right] * sine[factor] + imaginary[right] * cosine[factor];
                    real[right] = real[left] - oddReal;
                    imaginary[right] = imaginary[left] - oddImaginary;
                    real[left] += oddReal;
                    imaginary[left] += oddImaginary;
                }
            }
        }
        Array.Clear(powers);
        var scale = 1f / (count * count);
        for (var index = 1; index < rows.Length; index++)
        {
            var row = rows[index];
            if (row >= 0)
            {
                var power = (real[index] * real[index] + imaginary[index] * imaginary[index]) * scale;
                powers[row] = Math.Max(powers[row], power);
            }
        }
        for (var row = 0; row < powers.Length; row++)
        {
            var decibels = 10 * MathF.Log10(Math.Max(powers[row], 1e-20f));
            column[row] = (byte)Math.Clamp((decibels - minimumDb) * decibelScale, 0, 255);
        }
    }
}
