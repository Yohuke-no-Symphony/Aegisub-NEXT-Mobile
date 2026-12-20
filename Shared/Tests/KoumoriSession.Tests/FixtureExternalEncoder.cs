using AegiNext.Koumori;

namespace AegiNext.Mobile.KoumoriSession.Tests;

internal sealed class FixtureExternalEncoder(bool complete = true) : IKoumoriExternalEncoder
{
    internal int Calls { get; private set; }
    internal bool Disposed { get; private set; }

    public void Encode(float[] mel, float[] hidden, CancellationToken cancellationToken)
    {
        Assert.False(Disposed);
        cancellationToken.ThrowIfCancellationRequested();
        Assert.Equal(80 * 3000, mel.Length);
        Assert.Equal(1500 * 768, hidden.Length);
        Calls++;
        if (complete)
        {
            Array.Clear(hidden);
        }
        else
        {
            hidden[0] = 0;
        }
    }

    public void Dispose()
    {
        Assert.False(Disposed);
        Disposed = true;
    }
}
