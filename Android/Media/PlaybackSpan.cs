namespace AegiNext.Mobile.AndroidApp;

internal readonly record struct PlaybackSpan(double Start, double End)
{
    internal bool Contains(double seconds) => seconds >= Start && seconds < End;

    internal static PlaybackSpan? Between(double first, double second) =>
        first == second ? null : new(Math.Min(first, second), Math.Max(first, second));
}
