namespace AegiNext.Mobile.AndroidApp;

internal sealed class KoumoriTaskProgress(IProgress<double> progress, double start = .12, double end = 1) : IProgress<double>
{
    public void Report(double value)
    {
        progress.Report(start + (end - start) * value);
    }
}
