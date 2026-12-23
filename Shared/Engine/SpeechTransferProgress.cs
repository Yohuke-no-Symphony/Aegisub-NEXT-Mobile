using AegiNext.Speech;

namespace AegiNext.Mobile.Engine;

internal sealed class SpeechTransferProgress(IProgress<double>? progress, long length = 1)
    : IProgress<WhisperTransferProgress>, IProgress<long>
{
    public void Report(WhisperTransferProgress value) => progress?.Report(value.Percent / 100);
    public void Report(long value) => progress?.Report((double)value / length);
}
