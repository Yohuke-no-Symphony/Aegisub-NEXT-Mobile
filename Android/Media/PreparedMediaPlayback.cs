using Android.Views;
using AndroidX.Media3.ExoPlayer;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record PreparedMediaPlayback(IExoPlayer Player, TextureView? Surface, (int Width, int Height) VideoSize,
    int Quality, long[] FrameTimes, string Path)
{
    internal double? DecodedDuration { get; set; }
}
