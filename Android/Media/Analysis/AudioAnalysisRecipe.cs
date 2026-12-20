using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record AudioAnalysisRecipe
{
    internal int SpectrumSampleRate { get; init; } = 16000;
    internal int FftSize { get; init; } = 1024;
    internal int HopDivisor { get; init; } = 4;
    internal int FrequencyBins { get; init; } = 128;
    internal int WaveformBaseSamples { get; init; } = 512;
    internal int Window { get; init; }
    internal double MinimumFrequency { get; init; } = 40;
    internal double MaximumFrequency { get; init; } = 8000;
    internal double MinimumDecibels { get; init; } = -80;
    internal double MaximumDecibels { get; init; }
    internal int HopSize => FftSize / HopDivisor;
    internal int Decimation => AudioPcmFile.GRAPH_SAMPLE_RATE / SpectrumSampleRate;

    internal static AudioAnalysisRecipe Read(JsonNode? recipe)
    {
        var rate = Supported("SpectrumSampleRate", 16000, [8000, 16000, 24000, 48000]);
        var lowerHz = Math.Clamp(recipe.Number("MinimumFrequency", 40), 10, rate / 2.0 - 1);
        var minimumDb = Math.Clamp(recipe.Number("MinimumDecibels", -80), -160, -10);
        return new()
        {
            SpectrumSampleRate = rate,
            FftSize = Supported("FftSize", 1024, [512, 1024, 2048, 4096]),
            HopDivisor = Supported("HopDivisor", 4, [2, 4, 8]),
            FrequencyBins = Supported("FrequencyBins", 128, [64, 128, 256, 512]),
            WaveformBaseSamples = Supported("WaveformBaseSamples", 512, [128, 256, 512, 1024, 2048]),
            Window = Supported("Window", 0, [0, 1, 2]),
            MinimumFrequency = lowerHz,
            MaximumFrequency = Math.Clamp(recipe.Number("MaximumFrequency", 8000), lowerHz + 1, rate / 2.0),
            MinimumDecibels = minimumDb,
            MaximumDecibels = Math.Clamp(recipe.Number("MaximumDecibels", 0), Math.Max(-40, minimumDb + 10), Math.Min(20, minimumDb + 160))
        };

        int Supported(string key, int fallback, ReadOnlySpan<int> valid)
        {
            var value = (int)recipe.Number(key, fallback);
            return valid.Contains(value) ? value : fallback;
        }
    }
}
