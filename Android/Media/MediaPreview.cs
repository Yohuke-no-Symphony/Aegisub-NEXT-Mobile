using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class MediaPreview : IDisposable
{
    private readonly VideoView video;
    private readonly ImageView overlay;
    private readonly Handler handler = new(Looper.MainLooper!);
    private readonly Func<(MobileEngineSession Session, string Directory, JsonArray? Tracks, double Origin, double Aspect, int Quality)> renderState;
    private readonly Action<Exception> report;
    private MediaPlayer? player;
    private Bitmap? shown;
    private double position;
    private bool rendering;
    private bool reportedRenderFailure;
    private long revision;
    private double lastRendered = -1;
    private bool disposed;
    private double auditionEnd = -1;
    private double auditionStart;
    private bool loop;
    private bool karaoke;
    private float volume = 1;

    internal MediaPreview(Context context, Func<(MobileEngineSession, string, JsonArray?, double, double, int)> renderState, Action<Exception> report)
    {
        this.renderState = renderState;
        this.report = report;
        View = new FrameLayout(context);
        View.SetBackgroundColor(Color.Black);
        View.LayoutChange += (_, _) => Dirty();
        video = new VideoView(context);
        overlay = new ImageView(context);
        overlay.SetScaleType(ImageView.ScaleType.FitCenter);
        View.AddView(video, new FrameLayout.LayoutParams(-1, -1, GravityFlags.Center));
        View.AddView(overlay, new FrameLayout.LayoutParams(-1, -1));
        video.SetOnPreparedListener(new PreparedMediaListener(prepared =>
        {
            player = prepared;
            player?.SetVolume(volume, volume);
            Seek(position);
        }));
        video.Completion += (_, _) => { position = Duration; };
        video.Error += (_, e) =>
        {
            e.Handled = true;
            report(new IOException("媒体播放器无法解码所选音视频流。"));
        };
        handler.Post(Tick);
    }

    internal FrameLayout View { get; }
    internal bool Playing => video.IsPlaying;
    internal bool AuditioningKaraoke => karaoke && auditionEnd >= 0;
    internal double Duration { get; private set; }
    internal double Position => player is null ? position : Math.Max(0, video.CurrentPosition) / 1000.0;

    internal void Load(string? path, double seconds, double duration)
    {
        video.StopPlayback();
        player = null;
        reportedRenderFailure = false;
        auditionEnd = -1;
        position = seconds;
        Duration = duration;
        if (path is not null)
        {
            video.SetVideoPath(path);
        }
        Dirty();
    }

    internal void Seek(double seconds)
    {
        auditionEnd = -1;
        position = Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
        player?.SeekTo((long)(position * 1000), MediaPlayerSeekMode.Closest);
        Dirty();
    }

    internal void Audition(double start, double end, bool repeat, bool isKaraoke)
    {
        if (player is null || end <= start)
        {
            return;
        }
        Seek(start);
        auditionStart = position;
        auditionEnd = Math.Clamp(end, auditionStart, Duration > 0 ? Duration : double.MaxValue);
        loop = repeat;
        karaoke = isKaraoke;
        video.Start();
    }

    internal void StopAudition()
    {
        if (AuditioningKaraoke)
        {
            Pause();
        }
    }

    internal void SetAuditionLoop(bool enabled)
    {
        if (AuditioningKaraoke)
        {
            loop = enabled;
        }
    }

    internal void Pause()
    {
        if (video.IsPlaying)
        {
            position = Position;
            video.Pause();
        }
        auditionEnd = -1;
    }

    internal void Toggle()
    {
        if (video.IsPlaying)
        {
            Pause();
        }
        else if (player is not null)
        {
            video.Start();
        }
    }

    internal void SetVolume(double value)
    {
        volume = (float)Math.Clamp(value, 0, 1);
        player?.SetVolume(volume, volume);
    }

    internal void Dirty()
    {
        revision++;
        lastRendered = -1;
    }

    private async void Tick()
    {
        if (disposed)
        {
            return;
        }
        handler.PostDelayed(Tick, 40);
        var time = Position;
        if (auditionEnd >= 0 && time >= auditionEnd)
        {
            if (loop)
            {
                player?.SeekTo((long)(auditionStart * 1000), MediaPlayerSeekMode.Closest);
            }
            else
            {
                Pause();
            }
        }
        if (rendering || !View.IsShown || View.Width <= 0 || View.Height <= 0 || Math.Abs(time - lastRendered) < 0.014)
        {
            return;
        }
        var data = renderState();
        var (maxWidth, maxHeight) = data.Quality switch
        {
            1 => (1280, 720),
            2 => (1920, 1080),
            3 => (568, 320),
            _ => (960, 540)
        };
        var width = Math.Max(1, (int)Math.Min(Math.Min(View.Width, maxWidth), Math.Min(View.Height, maxHeight) * data.Aspect));
        var height = Math.Max(1, (int)Math.Round(width / data.Aspect));
        var version = revision;
        rendering = true;
        lastRendered = time;
        try
        {
            var next = await Task.Run(() => OverlayBitmap.Render(data.Session, time - data.Origin, width, height, data.Directory, data.Tracks));
            if (disposed || version != revision)
            {
                next.Dispose();
                return;
            }
            overlay.SetImageBitmap(next);
            shown?.Dispose();
            shown = next;
        }
        catch (Exception error)
        {
            if (!disposed && revision == version && !reportedRenderFailure)
            {
                reportedRenderFailure = true;
                global::Android.Util.Log.Error("AegiNextPreview", error.ToString());
                report(error);
            }
        }
        finally
        {
            rendering = false;
        }
    }

    public void Dispose()
    {
        disposed = true;
        handler.RemoveCallbacksAndMessages(null);
        video.StopPlayback();
        overlay.SetImageBitmap(null);
        shown?.Dispose();
        handler.Dispose();
    }
}
