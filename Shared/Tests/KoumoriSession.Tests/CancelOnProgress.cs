namespace AegiNext.Mobile.KoumoriSession.Tests;

internal sealed class CancelOnProgress(CancellationTokenSource cancellation) : IProgress<double>
{
    public void Report(double value) => cancellation.Cancel();
}
