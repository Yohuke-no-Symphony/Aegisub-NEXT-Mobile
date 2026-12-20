namespace AegiNext.Mobile.AndroidApp;

internal sealed class KoumoriTaskProgress(IProgress<double> progress) : IProgress<double>
{
    public void Report(double value)
    {
        progress.Report(.12 + .88 * value);
    }
}
