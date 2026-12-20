using Android.Graphics;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record TimelineAudioGraphRequest(AudioAnalysisSnapshot Snapshot, double Start, double End, double Offset,
    int Width, bool Wave, bool Spectrum, Color WaveColor, Color Low, Color Mid, Color High, double Gain,
    double Brightness, double Contrast)
{
    internal double FirstSample => (Start + Offset) * AudioPcmFile.GRAPH_SAMPLE_RATE;
    internal double EndSample => (End + Offset) * AudioPcmFile.GRAPH_SAMPLE_RATE;
}
