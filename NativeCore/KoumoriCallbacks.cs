using AegiNext.Koumori;

namespace AegiNext.Mobile.Engine;

internal sealed unsafe class KoumoriCallbacks : IProgress<KoumoriAnalysisProgress>, IDisposable
{
    private readonly void* context;
    private readonly delegate* unmanaged<void*, int> isCancelled;
    private readonly delegate* unmanaged<void*, double, void> progress;
    private readonly CancellationTokenSource source = new();
    private readonly Timer? timer;

    internal KoumoriCallbacks(void* context, delegate* unmanaged<void*, int> isCancelled,
        delegate* unmanaged<void*, double, void> progress)
    {
        this.context = context;
        this.isCancelled = isCancelled;
        this.progress = progress;
        if (isCancelled != null)
        {
            CheckCancellation();
            timer = new(_ => CheckCancellation(), null, 100, 100);
        }
    }

    internal CancellationToken Token => source.Token;

    private void CheckCancellation()
    {
        if (isCancelled(context) != 0)
        {
            source.Cancel();
        }
    }

    /// <inheritdoc />
    public void Report(KoumoriAnalysisProgress value)
    {
        if (progress != null)
        {
            progress(context, value.Fraction);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (timer is not null)
        {
            timer.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        source.Dispose();
    }
}
