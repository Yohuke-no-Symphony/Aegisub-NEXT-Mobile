using Android.Media;
using Java.Nio;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record MediaStreamInfo(int Index, string Mime, int Width, int Height, int Rotation, long DurationUs, bool Hdr, string Language,
    double FrameRate = 0)
{
    internal bool Video => Mime.StartsWith("video/", StringComparison.Ordinal);
}
