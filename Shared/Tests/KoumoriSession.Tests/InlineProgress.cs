namespace AegiNext.Mobile.KoumoriSession.Tests;

internal sealed class InlineProgress(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}
