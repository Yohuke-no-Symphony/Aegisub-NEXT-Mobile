namespace AegiNext.Mobile.AndroidApp;

internal sealed record AudioGraphData(int Width, AudioPeak[]? Peaks, byte[]? Spectrum, int FrequencyRows);
