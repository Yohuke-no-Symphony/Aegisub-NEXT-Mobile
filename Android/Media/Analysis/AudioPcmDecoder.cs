namespace AegiNext.Mobile.AndroidApp;

internal delegate void AudioPcmDecoder(string source, int track, string output, long sampleCount, Action<double> progress,
    CancellationToken token);
