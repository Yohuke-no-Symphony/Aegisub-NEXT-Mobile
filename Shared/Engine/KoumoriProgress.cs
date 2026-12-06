using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

internal sealed class KoumoriProgress(IProgress<double> progress) : IProgress<KoumoriAnalysisProgress>
{
    /// <inheritdoc />
    public void Report(KoumoriAnalysisProgress value) => progress.Report(value.Fraction);
}
