using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AegiNext.Mobile.Engine;
using System.Diagnostics;
using System.Text.Json.Nodes;
using PlaybackState = AndroidX.Media3.Common.BasePlayer.InterfaceConsts;
using Presentation = AndroidX.Media3.Effect.Presentation;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class MediaPreview : IDisposable
{
    private readonly ImageView overlay;
    private readonly Handler handler = new(Looper.MainLooper!);
    private readonly Func<(MobileEngineSession Session, string Directory, JsonArray? Tracks, double Origin, double Aspect, int Quality)> renderState;
    private readonly Action<Exception> report;
    private PreparedMediaPlayback? playback;
    private IExoPlayer? Player => playback?.Player;
    private int videoQuality = -1;
    private bool reportedPlaybackFailure;
    private Bitmap? shown;
    private double position;
    private long? tailStart;
    private double tailPosition;
    private double? lastPausedPosition;
    private bool rendering;
    private bool reportedRenderFailure;
    private long revision;
    private double lastRendered = -1;
    private bool disposed;
    private double auditionEnd = -1;
    private double auditionStart;
    private bool loop;
    private bool karaoke;
    private PlaybackSpan? transportRange;
    private bool transportLoop;
    private bool transportPlaying;
    private long appliedClippingStart;
    private long? appliedClippingEnd;
    private float volume = 1;

    internal MediaPreview(Context context, Func<(MobileEngineSession, string, JsonArray?, double, double, int)> renderState, Action<Exception> report)
    {
        this.renderState = renderState;
        this.report = report;
        View = new FrameLayout(context);
        View.SetBackgroundColor(Color.Black);
        View.LayoutChange += (_, _) =>
        {
            ResizeVideo();
            Dirty();
        };
        overlay = new ImageView(context);
        overlay.SetScaleType(ImageView.ScaleType.FitCenter);
        View.AddView(overlay, new FrameLayout.LayoutParams(-1, -1));
        handler.Post(Tick);
    }

    internal FrameLayout View { get; }
    internal bool Playing => tailStart.HasValue || Player?.IsPlaying == true;
    internal bool PlayRequested => tailStart.HasValue || Player?.PlayWhenReady == true;
    internal bool AuditioningKaraoke => karaoke && auditionEnd >= 0;
    internal double Duration { get; private set; }
    internal double RequestedPosition => position;
    private double PlaybackEnd => transportPlaying && transportRange is { } range ? range.End : Duration;
    internal double Position => tailStart is { } started
        ? Math.Min(PlaybackEnd, tailPosition + Stopwatch.GetElapsedTime(started).TotalSeconds)
        : Player is { IsPlaying: true } active ? AbsolutePlayerPosition(active) : position;

    private double AbsolutePlayerPosition(IExoPlayer active) => appliedClippingStart / 1_000_000d +
        Math.Max(0, active.CurrentPosition) / 1_000d;
    internal event Action? PausedPositionChanged;
    internal event Action? TransportCompleted;

    internal async Task<PreparedMediaPlayback> Prepare(string path, MediaStreamInfo? image, bool hasAudio, double seconds,
        long[] frameTimes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var context = View.Context!;
        using var builder = new ExoPlayerBuilder(context);
        var candidate = builder.Build()!;
        var quality = renderState().Quality;
        var size = VideoSize(image);
        var surface = image is null ? null : new TextureView(context)
        {
            // A zero-opacity TextureView can skip creating its decoder surface.
            Alpha = 0.01f,
            ImportantForAccessibility = ImportantForAccessibility.No
        };
        var staged = new PreparedMediaPlayback(candidate, surface, size, quality, frameTimes, path);
        try
        {
            candidate.SeekParameters = SeekParameters.Exact;
            candidate.SetAudioAttributes(AudioAttributes.Default!, true);
            using var file = new Java.IO.File(path);
            using var uri = Android.Net.Uri.FromFile(file);
            using var item = MediaItem.FromUri(uri)!;
            candidate.SetMediaItem(item, MediaTimingIndex.DecoderPosition(seconds, frameTimes));
            if (surface is not null)
            {
                // Keep the same decoder surface when promoting the staged preview into the workbench.
                View.AddView(surface, 0, VideoBounds(size));
                candidate.SetVideoTextureView(surface);
                SetVideoQuality(candidate, size, quality);
            }
            candidate.Prepare();
            var deadline = Stopwatch.StartNew();
            while (candidate.PlaybackState is not (PlaybackState.StateReady or PlaybackState.StateEnded) ||
                surface is { IsAvailable: false })
            {
                token.ThrowIfCancellationRequested();
                if (candidate.PlayerError is { } failure)
                {
                    throw new IOException("媒体播放器无法解码所选音视频流。", failure);
                }
                if (deadline.Elapsed >= TimeSpan.FromSeconds(12))
                {
                    throw new IOException("媒体播放器无法解码所选音视频流。");
                }
                await Task.Delay(25, token);
            }
            token.ThrowIfCancellationRequested();
            if (candidate.PlayerError is { } error)
            {
                throw new IOException("媒体播放器无法解码所选音视频流。", error);
            }
            if (candidate.CurrentTracks is not { } tracks ||
                tracks.IsTypeSelected(C.TrackTypeVideo) != (image is not null) ||
                tracks.IsTypeSelected(C.TrackTypeAudio) != hasAudio)
            {
                throw new IOException("媒体播放器无法解码所选音视频流。");
            }
            staged.DecodedDuration = candidate.Duration > 0 ? candidate.Duration / 1_000d : null;
            return staged;
        }
        catch
        {
            Release(staged);
            throw;
        }
    }

    internal void Load(PreparedMediaPlayback? prepared, double seconds, double duration)
    {
        if (playback is { } previous)
        {
            Release(previous);
        }
        playback = prepared;
        tailStart = null;
        videoQuality = prepared?.Quality ?? -1;
        reportedRenderFailure = reportedPlaybackFailure = false;
        Duration = duration;
        position = Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
        auditionEnd = -1;
        transportRange = null;
        transportPlaying = false;
        appliedClippingStart = 0;
        appliedClippingEnd = null;
        ResizeVideo();
        if (prepared is not null)
        {
            prepared.Player.Volume = volume;
        }
        UpdateVideoVisibility();
        Dirty();
    }

    internal void Release(PreparedMediaPlayback prepared)
    {
        if (prepared.Surface is { } surface)
        {
            prepared.Player.ClearVideoTextureView(surface);
            View.RemoveView(surface);
            surface.Dispose();
        }
        prepared.Player.Release();
        prepared.Player.Dispose();
    }

    internal void Seek(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            return;
        }
        if (auditionEnd >= 0 || transportPlaying && transportRange is { } range && !range.Contains(seconds))
        {
            Pause();
        }
        if (!transportPlaying)
        {
            SetPlaybackSource(null, seconds);
        }
        Reposition(seconds);
    }

    internal void SetTransportSelection(PlaybackSpan? selection, bool selectionRequired, double? seekPosition = null)
    {
        var resume = transportPlaying && PlayRequested;
        var start = seekPosition ?? Position;
        if (resume)
        {
            Pause();
        }
        transportRange = selection;
        if (resume && (!selectionRequired || selection.HasValue) &&
            !(seekPosition is { } destination && destination >= Duration))
        {
            StartTransport(start);
        }
        else if (seekPosition is { } position)
        {
            Seek(position);
        }
    }

    internal void SetTransportLoop(bool enabled) => transportLoop = enabled;

    private void SetPlaybackSource(PlaybackSpan? range, double position)
    {
        if (playback is not { } prepared)
        {
            return;
        }
        var active = prepared.Player;
        var decodedDuration = DecodedDuration(active);
        var start = range is { } bounds && bounds.Start < decodedDuration
            ? (long)Math.Ceiling(bounds.Start * 1_000_000) : 0;
        long? end = range is { } bound && bound.End < decodedDuration
            ? (long)Math.Floor(bound.End * 1_000_000) : null;
        if (appliedClippingStart == start && appliedClippingEnd == end)
        {
            return;
        }
        using var file = new Java.IO.File(prepared.Path);
        using var uri = Android.Net.Uri.FromFile(file);
        using var builder = new MediaItem.Builder();
        builder.SetUri(uri);
        if (start > 0 || end.HasValue)
        {
            using var clipping = new MediaItem.ClippingConfiguration.Builder();
            clipping.SetStartPositionUs(start);
            if (end is { } upper)
            {
                clipping.SetEndPositionUs(upper);
            }
            using var configuration = clipping.Build();
            builder.SetClippingConfiguration(configuration);
        }
        using var item = builder.Build();
        active.SetMediaItem(item, MediaTimingIndex.DecoderPosition(Math.Max(0, Math.Min(position, decodedDuration) - start / 1_000_000d), []));
        active.Prepare();
        appliedClippingStart = start;
        appliedClippingEnd = end;
    }

    internal bool TryStepFrame(int frames)
    {
        if (playback is not { FrameTimes.Length: > 0 } prepared)
        {
            return false;
        }
        Seek(MediaTimingIndex.Step(position, frames, prepared.FrameTimes));
        return true;
    }

    private void Reposition(double seconds, bool useContainingFrame = true)
    {
        var wasPlaying = PlayRequested;
        tailStart = null;
        position = Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
        if (playback is { } prepared)
        {
            var active = prepared.Player;
            var target = Math.Min(position, DecodedDuration(active));
            var relative = Math.Max(0, target - appliedClippingStart / 1_000_000d);
            active.SeekTo(MediaTimingIndex.DecoderPosition(relative,
                appliedClippingStart == 0 && useContainingFrame && !wasPlaying ? prepared.FrameTimes : []));
            if (wasPlaying)
            {
                Play(active);
            }
        }
        UpdateVideoVisibility();
        Dirty();
    }

    internal void Audition(double start, double end, bool repeat, bool isKaraoke)
    {
        if (Player is not { } active || end <= start)
        {
            return;
        }
        Pause();
        SetPlaybackSource(null, start);
        Reposition(start, useContainingFrame: false);
        auditionStart = position;
        auditionEnd = Math.Clamp(end, auditionStart, Duration > 0 ? Duration : double.MaxValue);
        loop = repeat;
        karaoke = isKaraoke;
        Play(active);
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
        if (tailStart.HasValue)
        {
            position = Position;
            tailStart = null;
        }
        else if (Player is { PlayWhenReady: true } active)
        {
            position = active.PlaybackState == PlaybackState.StateEnded
                ? Math.Min(PlaybackEnd, DecodedDuration(active)) : AbsolutePlayerPosition(active);
            active.Pause();
            if (position < Duration && playback is { FrameTimes.Length: > 0 })
            {
                Reposition(position);
            }
        }
        auditionEnd = -1;
        transportPlaying = false;
    }

    internal void Toggle(bool selectionRequired)
    {
        if (PlayRequested)
        {
            Pause();
        }
        else if (!selectionRequired || transportRange.HasValue)
        {
            StartTransport(position);
        }
    }

    private void StartTransport(double requested)
    {
        if (Player is not { } active)
        {
            return;
        }
        var start = transportRange is { } range
            ? range.Contains(requested) ? requested : range.Start
            : requested >= Duration ? 0 : requested;
        SetPlaybackSource(transportRange, start);
        Reposition(start, useContainingFrame: false);
        transportPlaying = true;
        Play(active);
    }

    private void Play(IExoPlayer active)
    {
        if (position >= DecodedDuration(active) && position < PlaybackEnd)
        {
            active.Pause();
            tailStart = Stopwatch.GetTimestamp();
            tailPosition = position;
        }
        else
        {
            active.Play();
        }
        UpdateVideoVisibility();
    }

    private double DecodedDuration(IExoPlayer active) =>
        Math.Min(Duration, playback?.DecodedDuration ?? (active.Duration > 0 ? active.Duration / 1_000d : Duration));

    private void FinishTransport()
    {
        var end = PlaybackEnd;
        Pause();
        position = end;
        if (transportLoop)
        {
            StartTransport(transportRange?.Start ?? 0);
        }
        else
        {
            Dirty();
            TransportCompleted?.Invoke();
        }
    }

    private void UpdateVideoVisibility()
    {
        if (playback is { Surface: { } surface, Player: { } active })
        {
            var showVideo = DecodedDuration(active) >= Duration || position < DecodedDuration(active);
            surface.Alpha = showVideo ? 1 : 0;
        }
    }

    internal void SetVolume(double value)
    {
        volume = (float)Math.Clamp(value, 0, 1);
        if (Player is { } active)
        {
            active.Volume = volume;
        }
    }

    private static (int Width, int Height) VideoSize(MediaStreamInfo? stream) => stream switch
    {
        null => (0, 0),
        { Rotation: 90 or 270 } => (stream.Height, stream.Width),
        _ => (stream.Width, stream.Height)
    };

    private void ResizeVideo()
    {
        if (playback is not { Surface: { } surface, VideoSize: var videoSize } || View.Width <= 0 || View.Height <= 0)
        {
            return;
        }
        var bounds = VideoBounds(videoSize);
        if (surface.LayoutParameters is FrameLayout.LayoutParams current &&
            (current.Width != bounds.Width || current.Height != bounds.Height))
        {
            surface.LayoutParameters = bounds;
        }
    }

    private FrameLayout.LayoutParams VideoBounds((int Width, int Height) source)
    {
        var screen = View.Resources!.DisplayMetrics!;
        var available = (Width: View.Width > 0 ? View.Width : screen.WidthPixels,
            Height: View.Height > 0 ? View.Height : screen.HeightPixels);
        var size = source.Width > 0 && source.Height > 0 ? Fit(source, available, allowUpscale: true) : available;
        return new FrameLayout.LayoutParams(size.Width, size.Height, GravityFlags.Center);
    }

    private static (int Width, int Height) Limit(int quality) => quality switch
    {
        1 => (1280, 720),
        2 => (1920, 1080),
        3 => (568, 320),
        _ => (960, 540)
    };

    private static (int Width, int Height) Fit((int Width, int Height) size, (int Width, int Height) limit, bool allowUpscale = false)
    {
        var scale = Math.Min((double)limit.Width / size.Width, (double)limit.Height / size.Height);
        if (!allowUpscale)
        {
            scale = Math.Min(1, scale);
        }
        return (Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)));
    }

    private void ApplyVideoQuality(int quality)
    {
        if (playback is { Player: { } active, VideoSize: var videoSize } && videoSize.Width > 0 && videoSize.Height > 0 &&
            quality != videoQuality)
        {
            SetVideoQuality(active, videoSize, quality);
            videoQuality = quality;
        }
    }

    private static void SetVideoQuality(IExoPlayer player, (int Width, int Height) source, int quality)
    {
        if (source.Width > 0 && source.Height > 0)
        {
            var limits = Fit(source, Limit(quality));
            player.SetVideoEffects(limits == source ? [] : [Presentation.CreateForHeight(limits.Height)!]);
        }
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
        if (Player is { } active)
        {
            if (!reportedPlaybackFailure && active.PlayerError is { } failure)
            {
                reportedPlaybackFailure = true;
                Pause();
                report(new IOException("媒体播放器无法解码所选音视频流。", failure));
            }
            if (active is { PlayWhenReady: true, PlaybackState: PlaybackState.StateEnded })
            {
                position = Math.Min(PlaybackEnd, DecodedDuration(active));
                if (transportPlaying && (appliedClippingEnd != null || position >= PlaybackEnd))
                {
                    FinishTransport();
                }
                else if (position < PlaybackEnd)
                {
                    Play(active);
                }
                else
                {
                    active.Pause();
                }
            }
        }
        var time = Position;
        if (auditionEnd >= 0 && time >= auditionEnd)
        {
            if (loop)
            {
                Reposition(auditionStart, useContainingFrame: false);
            }
            else
            {
                Pause();
            }
        }
        else if (transportPlaying && time >= PlaybackEnd)
        {
            FinishTransport();
            time = Position;
        }
        else if (tailStart.HasValue && time >= Duration)
        {
            Pause();
        }
        if (View.KeepScreenOn != Playing)
        {
            View.KeepScreenOn = Playing;
        }
        if (Playing)
        {
            position = time;
            lastPausedPosition = null;
        }
        else if (lastPausedPosition != time)
        {
            lastPausedPosition = time;
            PausedPositionChanged?.Invoke();
        }
        if (rendering || !View.IsShown || View.Width <= 0 || View.Height <= 0 ||
            (Playing ? Math.Abs(time - lastRendered) < 0.014 : time == lastRendered))
        {
            return;
        }
        var data = renderState();
        ApplyVideoQuality(data.Quality);
        var (maxWidth, maxHeight) = Limit(data.Quality);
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
        if (playback is { } active)
        {
            Release(active);
            playback = null;
        }
        overlay.SetImageBitmap(null);
        shown?.Dispose();
        handler.Dispose();
    }
}
