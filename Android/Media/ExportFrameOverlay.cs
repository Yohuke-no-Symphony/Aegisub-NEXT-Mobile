using Android.Graphics;
using AndroidX.Media3.Common;
using AndroidX.Media3.Effect;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;
using FrameSize = AndroidX.Media3.Common.Util.Size;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ExportFrameOverlay : BitmapOverlay
{
    private readonly MobileEngineSession session;
    private readonly Bitmap frame;
    private readonly string directory;
    private readonly double origin;
    private StaticOverlaySettings settings = new StaticOverlaySettings.Builder().Build()!;
    private long lastTimeUs = long.MinValue;
    private Exception? failure;

    internal ExportFrameOverlay(MobileEngineSession session, string directory, int width, int height, double origin)
    {
        this.session = session;
        this.directory = directory;
        this.origin = origin;
        frame = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
    }

    internal Exception? Failure => Volatile.Read(ref failure);

    /// <inheritdoc />
    public override void Configure(FrameSize? size)
    {
        ArgumentNullException.ThrowIfNull(size);
        base.Configure(size);
        var replacement = new StaticOverlaySettings.Builder()
            .SetScale((float)size.Width / frame.Width, (float)size.Height / frame.Height)!
            .Build()!;
        settings.Dispose();
        settings = replacement;
    }

    /// <inheritdoc />
    public override IOverlaySettings GetOverlaySettings(long presentationTimeUs) => settings;

    /// <inheritdoc />
    public override Bitmap GetBitmap(long presentationTimeUs)
    {
        if (presentationTimeUs == lastTimeUs || Failure is not null)
        {
            return frame;
        }

        try
        {
            var request = new JsonObject
            {
                ["time"] = EngineJson.Time(presentationTimeUs / 1_000_000.0 - origin),
                ["projectDirectory"] = directory
            };
            frame.EraseColor(Color.Transparent);
            session.ReadRenderedPixels(EngineJson.Bytes(request), OverlayBitmap.CopyPixels, frame);
            lastTimeUs = presentationTimeUs;
        }
        catch (Exception error)
        {
            Interlocked.CompareExchange(ref failure, error, null);
        }

        return frame;
    }

    internal void Close()
    {
        frame.Dispose();
        settings.Dispose();
        Dispose();
    }
}
