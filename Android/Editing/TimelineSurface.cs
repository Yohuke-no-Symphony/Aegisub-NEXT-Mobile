using Android.Graphics;
using Android.Views;
using AegiNext.Application.Workspace;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class TimelineSurface : View
{
    private readonly WorkbenchScreen screen;
    private readonly Paint paint = new(PaintFlags.AntiAlias);
    private readonly Dictionary<string, string> subtitleTitles = new(StringComparer.Ordinal);
    private JsonObject[] tracks = [];
    private EditingTimestamp[] clipBoundaries = [];
    private EditingTimestamp[] dragBoundaries = [];
    private double[] modelStarts = [];
    private double[] modelEnds = [];
    private EditingTimestamp[] energyBoundaries = [];
    private double energyPeakSeconds;
    private JsonArray? peaks;
    private Bitmap? audioBitmap;
    private Bitmap? spectrumBitmap;
    private readonly RectF audioBounds = new();
    private double graphStart;
    private double graphEnd;
    private bool graphRunning;
    private bool graphDisposed;
    private Color selectedColor;
    private Color inactiveColor;
    private Color startColor;
    private Color endColor;
    private readonly HashSet<string> collapsed = [];
    private double origin;
    private string? clipToCenter;
    private bool viewportNeedsLayout = true;
    private const double MINIMUM_SCALE = 1d / 60;
    private const double MAXIMUM_SCALE = 48_000;
    private double zoom = 45;
    private TextView? scaleLabel;
    private TextView? classicHint;
    private bool AudioSnap => Show("TimelineAudioSnapEnabled", false);
    private bool follow = true;
    private float verticalOffset;
    private float downX;
    private float downY;
    private double downOrigin;
    private float downVertical;
    private float pinchWidth;
    private double pinchZoom;
    private double pinchTime;
    private long userNavigatedUntil;
    private bool hadPinch;
    private bool moved;
    private bool menuOpened;
    private bool fingerGesture;
    private bool editsPressedClip;
    private bool rangeGesture;
    private bool rangeClickUsesPlayhead;
    private double rangeAnchor;
    private double rangePlayhead;
    private PlaybackSpan? rangeDraft;
    private float dragX;
    private float dragY;
    private (float X, float Y, bool Leading)? dragOffsetAnchor;
    private float hoverX = -1;
    private float hoverY = -1;
    private JsonObject? pressed;
    private JsonObject? marker;
    private string? dragTrack;
    private string edge = "";
    private EditingTimestamp? trimBoundary;
    private EditingTimestamp? classicStart;
    private long graphVersion;
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private float Header => Math.Min(Ui.Unit(112), Math.Max(Ui.Unit(60), Width * .16f));
    private float Ruler => Ui.Unit(27);
    private float ClipHeight => Ui.Unit(34);
    private float MarkerHeight => Ui.Unit(21);
    private float WaveHeight => IsAudioTrackVisible(AudioTrackKind.WAVEFORM) ? Ui.Unit(AudioTrackHeight(AudioTrackKind.WAVEFORM)) : 0;
    private float SpectrumHeight => IsAudioTrackVisible(AudioTrackKind.SPECTROGRAM) ? Ui.Unit(AudioTrackHeight(AudioTrackKind.SPECTROGRAM)) : 0;
    private float AudioHeight => WaveHeight + SpectrumHeight;
    private float TrackTop => Ruler + AudioHeight;
    private float Density => Ui.Activity.Resources!.DisplayMetrics!.Density;
    private double Scale => Density * zoom;
    private void SaveViewport() => Host.SetWorkspaceViewport(new(origin, zoom, verticalOffset / Density));
    private bool Show(string key, bool fallback) => Host.Settings.Flag(key, fallback);

    internal TimelineSurface(WorkbenchScreen screen) : base(screen.Ui.Activity)
    {
        this.screen = screen;
        accessibility = new(this);
        screen.AudioTrackHeights.Changed += OnAudioTrackHeightsChanged;
        AndroidX.Core.View.ViewCompat.SetAccessibilityDelegate(this, accessibility);
        Focusable = true;
        Clickable = true;
    }

    internal void ResetViewport()
    {
        ResetAudioTrackResize();
        EndRangeGesture();
        var workspace = Host.ProjectWorkspace;
        var viewport = workspace.Viewport;
        origin = viewport?.StartSeconds ?? 0;
        verticalOffset = (float)(viewport?.VerticalOffset ?? 0) * Density;
        zoom = Math.Clamp(viewport?.PixelsPerSecond ?? 45, MINIMUM_SCALE, MAXIMUM_SCALE);
        follow = workspace.FollowPlayback;
        clipToCenter = null;
        viewportNeedsLayout = true;
        collapsed.Clear();
        collapsed.UnionWith(workspace.Timeline.CollapsedTrackIds.Select(id => id.ToString()));
        classicStart = null;
        UpdateScaleLabel();
    }

    internal void RefreshData()
    {
        if (audioTrackResize is { } resize && !IsAudioTrackVisible(resize.Kind))
        {
            FinishAudioTrackResize(false);
        }
        var state = Host.State;
        tracks = state.Rows("sceneTracks").ToArray();
        subtitleTitles.Clear();
        var emptySubtitle = Ui.L("空字幕");
        foreach (var cue in state.Rows("tracks").SelectMany(track => track.Rows("cues")))
        {
            var text = cue.Text("text");
            subtitleTitles[cue.Text("id")] = text.Length == 0 ? emptySubtitle : text;
        }
        clipBoundaries = Boundaries();
        modelStarts = ReadModelBoundaries(state, "start");
        modelEnds = ReadModelBoundaries(state, "end");
        if (pressed != null)
        {
            dragBoundaries = Boundaries(pressed.Text("id"));
            trimBoundary = FindTrimBoundary(pressed);
        }
        viewportNeedsLayout = true;
        selectedColor = SettingColor("TimelineClips.SelectedClip", "#4568DCB8");
        inactiveColor = SettingColor("TimelineClips.InactiveClip", "#8490A033");
        startColor = SettingColor("TimelineClips.StartLine", "#75D4A4");
        endColor = SettingColor("TimelineClips.EndLine", "#EB8795");
        RefreshGraph();
        accessibility.InvalidateRoot();
        Invalidate();
    }

    internal void ReturnToViewport(string? clipId)
    {
        clipToCenter = clipId;
        viewportNeedsLayout = true;
        DelayPlaybackFollow();
    }

    protected override void OnSizeChanged(int width, int height, int oldWidth, int oldHeight)
    {
        base.OnSizeChanged(width, height, oldWidth, oldHeight);
        viewportNeedsLayout = true;
    }

    private void LayoutViewport()
    {
        if (!viewportNeedsLayout || Width <= Header || Height <= Ruler)
        {
            return;
        }
        viewportNeedsLayout = false;
        var previousOrigin = origin;
        var previousVerticalOffset = verticalOffset;
        origin = Math.Clamp(origin, 0, MaximumOrigin);
        verticalOffset = Math.Clamp(verticalOffset, 0, MaximumVertical);
        if (clipToCenter is { } id)
        {
            clipToCenter = null;
            CenterClip(id);
            DelayPlaybackFollow();
        }
        if (origin != previousOrigin || verticalOffset != previousVerticalOffset)
        {
            RefreshGraph();
            accessibility.InvalidateRoot();
        }
    }

    private void CenterClip(string id)
    {
        for (var index = 0; index < tracks.Length; index++)
        {
            if (tracks[index].Rows("clips").FirstOrDefault(clip => clip.Text("id") == id) is not { } clip)
            {
                continue;
            }
            var midpoint = (clip["start"].Seconds() + clip["end"].Seconds()) / 2;
            origin = Math.Clamp(midpoint - (Width - Header) / (2 * Scale), 0, MaximumOrigin);
            var top = TrackY(index);
            if (top < Ruler)
            {
                verticalOffset = Math.Clamp(verticalOffset + top - Ruler, 0, MaximumVertical);
            }
            else if (top + ClipHeight > Height)
            {
                verticalOffset = Math.Clamp(verticalOffset + top + ClipHeight - Height, 0, MaximumVertical);
            }
            return;
        }
    }

    private Color SettingColor(string key, string fallback)
    {
        return WorkbenchUi.FromCss(Host.Settings.At(key)?.ToString() ?? fallback, fallback);
    }

    private void RefreshGraph()
    {
        var version = ++graphVersion;
        PostDelayed(() =>
        {
            if (version == graphVersion && !graphRunning && !graphDisposed && IsAttachedToWindow && Width > Header)
            {
                LoadGraph(version);
            }
        }, 70);
    }

    private async void LoadGraph(long version)
    {
        graphRunning = true;
        try
        {
            var start = origin;
            var end = ProjectTime(Width);
            var shift = EditingTimestamp.From(Host.State["media"]?["playbackOrigin"]);
            var request = new JsonObject
            {
                ["kind"] = "audioGraph",
                ["start"] = start + shift.Seconds,
                ["end"] = end + shift.Seconds,
                ["width"] = Math.Min(768, Math.Max(1, Width - (int)Header)),
                ["includeEnergyBoundaries"] = AudioSnap
            };
            var graph = await Task.Run(() => Host.Query(request));
            if (version != graphVersion || graphDisposed || !IsAttachedToWindow)
            {
                return;
            }
            peaks = graph["peaks"] as JsonArray;
            energyPeakSeconds = graph.Number("energySampleStride") / AudioAnalysis.GRAPH_SAMPLE_RATE;
            energyBoundaries = (graph["energyBoundarySamples"] as JsonArray ?? [])
                .Select(sample => new EditingTimestamp(sample!.GetValue<long>(), AudioAnalysis.GRAPH_SAMPLE_RATE) - shift).ToArray();
            var (wave, spectrum) = CreateAudioBitmaps(graph);
            audioBitmap?.Dispose();
            audioBitmap = wave;
            spectrumBitmap?.Dispose();
            spectrumBitmap = spectrum;
            graphStart = start;
            graphEnd = end;
            Invalidate();
        }
        catch (IOException)
        {
            peaks = null;
            energyBoundaries = [];
        }
        catch (ObjectDisposedException)
        {
            peaks = null;
            energyBoundaries = [];
        }
        catch (OperationCanceledException)
        {
            energyBoundaries = [];
        }
        finally
        {
            graphRunning = false;
            if (!graphDisposed && IsAttachedToWindow && version != graphVersion)
            {
                RefreshGraph();
            }
        }
    }

    private (Bitmap? Wave, Bitmap? Spectrum) CreateAudioBitmaps(JsonObject graph)
    {
        if (graph["peaks"] is not JsonArray bins || bins.Count == 0)
        {
            return (null, null);
        }
        var width = bins.Count;
        const int height = 96;
        var wavePixels = new int[width * height];
        var spectrumPixels = new int[width * height];
        var spectrum = graph["spectrum"] as JsonArray;
        var waveColor = SettingColor("AudioGraph.Waveform", "#79D5DBB0").ToArgb();
        var low = SettingColor("AudioGraph.Low", "#161A22");
        var mid = SettingColor("AudioGraph.Mid", "#2F53AC");
        var high = SettingColor("AudioGraph.High", "#FFF816");
        var display = Host.Settings["AudioAnalysis"]?["Display"];
        var gain = display.Number("WaveformGain", 1);
        var brightness = display.Number("SpectrumBrightness", 1);
        var contrast = display.Number("SpectrumContrast", 1);
        var showWave = Show("TimelineWaveformVisible", true);
        var showSpectrum = Show("TimelineSpectrumVisible", false);
        var palette = new int[256];
        for (var i = 0; i < palette.Length; i++)
        {
            var fraction = Math.Clamp((i / 255d - 0.5) * contrast + 0.5, 0, 1) * brightness;
            var from = fraction <= 0.5 ? low : mid;
            var to = fraction <= 0.5 ? mid : high;
            var mix = Math.Clamp(fraction <= 0.5 ? fraction * 2 : (fraction - 0.5) * 2, 0, 1);
            int Blend(byte a, byte b) => (int)(a + (b - a) * mix);
            palette[i] = Color.Rgb(Blend(from.R, to.R), Blend(from.G, to.G), Blend(from.B, to.B)).ToArgb();
        }
        for (var x = 0; x < width; x++)
        {
            if (showSpectrum && spectrum != null && x < spectrum.Count && spectrum[x] is JsonArray bands && bands.Count != 0)
            {
                for (var bin = 0; bin < bands.Count; bin++)
                {
                    var value = Math.Clamp(bands[bin]?.GetValue<double>() ?? 0, 0, 1);
                    var argb = palette[(int)(255 * value)];
                    var first = height - (bin + 1) * height / bands.Count;
                    var last = height - bin * height / bands.Count;
                    for (var y = first; y < last; y++)
                    {
                        spectrumPixels[y * width + x] = argb;
                    }
                }
            }
            if (showWave)
            {
                var top = Math.Clamp((int)((1 - bins[x].Number("max") * gain) * (height - 1) / 2), 0, height - 1);
                var bottom = Math.Clamp((int)((1 - bins[x].Number("min") * gain) * (height - 1) / 2), 0, height - 1);
                for (var y = top; y <= bottom; y++)
                {
                    wavePixels[y * width + x] = waveColor;
                }
            }
        }
        return (showWave ? Bitmap.CreateBitmap(wavePixels, width, height, Bitmap.Config.Argb8888!) : null,
            showSpectrum ? Bitmap.CreateBitmap(spectrumPixels, width, height, Bitmap.Config.Argb8888!) : null);
    }

    private float TimeX(double time) => Header + (float)((time - origin) * Scale);
    private double ProjectTime(float x) => Math.Max(0, origin + (x - Header) / Scale);
    private double LastTime => Math.Max(10, Math.Max(Host.DurationSeconds,
        tracks.SelectMany(t => t.Rows("clips")).Select(c => c["end"].Seconds()).DefaultIfEmpty(0).Max()));
    private double MaximumOrigin => Math.Max(0, LastTime - Math.Max(1, Width - Header) / Scale);
    private float MaximumVertical => Math.Max(0, AudioHeight + tracks.Sum(RowHeight) - (Height - Ruler));
    private static bool HasMarkers(JsonObject track) => track.Rows("clips").Any(clip => clip.Rows("keyframes").Any());
    private float RowHeight(JsonObject track) => ClipHeight + (HasMarkers(track) && !collapsed.Contains(track.Text("id")) ? MarkerHeight : 0);
    private float TrackY(int index) => TrackTop + tracks.Take(Math.Max(0, index)).Sum(RowHeight) - verticalOffset;
    private JsonObject? TrackAt(float y, bool clipsOnly = false)
    {
        if (y < Ruler)
        {
            return null;
        }
        var rowPosition = TrackTop - verticalOffset;
        foreach (var track in tracks)
        {
            var next = rowPosition + RowHeight(track);
            if (rowPosition <= y && y < next)
            {
                return !clipsOnly || y < rowPosition + ClipHeight ? track : null;
            }
            rowPosition = next;
        }
        return null;
    }

    private JsonObject? Hit(float x, float y)
    {
        if (x < Header || TrackAt(y) is not { } track)
        {
            return null;
        }
        var row = TrackY(Array.IndexOf(tracks, track));
        if (y < row + Ui.Unit(2) || y >= row + ClipHeight - Ui.Unit(2))
        {
            return null;
        }
        return track.Rows("clips").FirstOrDefault(clip =>
        {
            var left = TimeX(clip["start"].Seconds());
            var right = Math.Max(TimeX(clip["end"].Seconds()), left + Ui.Unit(5));
            return x >= left - Ui.Unit(2) && x <= right;
        });
    }

    private (JsonObject Clip, JsonObject Key)? MarkerHit(float x, float y)
    {
        if (x < Header || TrackAt(y) is not { } track || collapsed.Contains(track.Text("id")))
        {
            return null;
        }
        var row = TrackY(Array.IndexOf(tracks, track));
        if (y < row + ClipHeight)
        {
            return null;
        }
        (JsonObject Clip, JsonObject Key)? result = null;
        var closest = (float)Ui.Unit(8);
        foreach (var clip in track.Rows("clips"))
        {
            foreach (var key in clip.Rows("keyframes"))
            {
                var distance = Math.Abs(x - TimeX(key["time"].Seconds()));
                if (distance < closest)
                {
                    result = (clip, key);
                    closest = distance;
                }
            }
        }
        return result;
    }

    private bool IsClipSelected(string id) => screen.SelectedLayer == id || screen.Selection.Contains(id);

    private bool CanDragClip(JsonObject clip) => !fingerGesture || IsClipSelected(clip.Text("id"));

    private string ClipEdge(JsonObject clip, float x, bool forFinger = false)
    {
        var left = TimeX(clip["start"].Seconds());
        var right = TimeX(clip["end"].Seconds());
        if (forFinger)
        {
            right = Math.Max(right, left + Ui.Unit(5));
            var third = (right - left) / 3;
            if (x < left + third)
            {
                return "start";
            }
            return x >= right - third ? "end" : "move";
        }
        if (clip.Text("id") != screen.SelectedLayer || right - left <= Ui.Unit(24))
        {
            return "move";
        }
        if (x <= left + Ui.Unit(10))
        {
            return "start";
        }
        return x >= right - Ui.Unit(10) ? "end" : "move";
    }

    private EditingTimestamp[] Boundaries(string? excludedId = null)
    {
        return tracks.SelectMany(track => track.Rows("clips")).Where(clip => clip.Text("id") != excludedId)
            .SelectMany(clip => new[] { EditingTimestamp.From(clip["start"]), EditingTimestamp.From(clip["end"]) })
            .Order().ToArray();
    }

    private void Rect(Canvas canvas, float x, float y, float right, float bottom, Color color)
    {
        paint.Color = color;
        canvas.DrawRect(x, y, right, bottom, paint);
    }

    private void Text(Canvas canvas, string text, float x, float y, Color color, int size = 12, bool monospaced = false)
    {
        paint.Color = color;
        paint.TextSize = Ui.Unit(size);
        paint.SetTypeface(monospaced ? Typeface.Monospace : Typeface.Default);
        canvas.DrawText(text, x, y, paint);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        LayoutViewport();
        canvas.DrawColor(Ui.Canvas);
        canvas.Save();
        canvas.ClipRect(Header, 0, Width, Height);
        DrawAudio(canvas);
        var isDraggingClip = editsPressedClip && moved && !hadPinch && pressed != null && CanDragClip(pressed);
        var preview = isDraggingClip && marker == null ? TimingDrag(dragX, dragY) : null;
        (EditingTimestamp Time, EditingTimestamp? Target)? markerPreview =
            isDraggingClip && marker != null ? MarkerTime(pressed!, dragX) : null;
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(item => item?.ToString()).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var y = TrackY(i);
            var rowHeight = RowHeight(track);
            if (y + rowHeight <= Ruler || y > Height)
            {
                continue;
            }
            var tint = TrackTint(i, visible?.Contains(track.Text("id")) != false);
            canvas.Save();
            canvas.ClipRect(Header, Math.Max(y, Ruler), Width, y + rowHeight);
            Rect(canvas, Header, y, Width, y + rowHeight, i % 2 == 0 ? Ui.Canvas : Ui.Inset);
            Rect(canvas, Header, y + rowHeight - 1, Width, y + rowHeight, Ui.Line);
            var clips = track.Rows("clips").Where(clip => preview == null || clip != pressed);
            if (preview is { } target && target.Track == track.Text("id"))
            {
                clips = clips.Append(pressed!);
            }
            foreach (var clip in clips)
            {
                var left = TimeX(clip == pressed && preview is { } timing ? timing.Start.Seconds : clip["start"].Seconds());
                var right = Math.Max(left + Ui.Unit(5),
                    TimeX(clip == pressed && preview is { } end ? end.End.Seconds : clip["end"].Seconds()));
                if (right < Header || left > Width)
                {
                    continue;
                }
                var id = clip.Text("id");
                var selected = clip == pressed && (preview != null || markerPreview != null) ||
                    IsClipSelected(id);
                DrawClip(canvas, clip, left, right, y, tint, selected);
            }
            if (rowHeight > ClipHeight)
            {
                foreach (var clip in track.Rows("clips"))
                {
                    foreach (var key in clip.Rows("keyframes"))
                    {
                        var time = key == marker && markerPreview is { } drag ? drag.Time.Seconds : key["time"].Seconds();
                        DrawMarker(canvas, TimeX(time), y + ClipHeight + MarkerHeight / 2, tint);
                    }
                }
            }
            canvas.Restore();
        }
        Rect(canvas, Header, 0, Width, Ruler, Ui.Inset);
        DrawTimelineSelection(canvas);
        var step = RulerInterval;
        var minor = step / 5;
        var firstTick = (long)Math.Ceiling(origin / minor);
        var lastTick = (long)Math.Floor(ProjectTime(Width) / minor);
        for (var tick = firstTick; tick <= lastTick; tick++)
        {
            var time = tick * minor;
            var x = TimeX(time);
            if (tick % 5 == 0)
            {
                Rect(canvas, x, Ruler - Ui.Unit(7), x + 1, Height, WorkbenchUi.WithOpacity(Ui.Line, .65f));
                var stamp = WorkbenchData.Clock(time);
                Text(canvas, step >= 1 ? stamp[..stamp.IndexOf('.')] : stamp, x + Ui.Unit(4), Ui.Unit(14), Ui.Secondary, 10, true);
            }
            else
            {
                Rect(canvas, x, Ruler - Ui.Unit(4), x + 1, Ruler, Ui.Line);
            }
        }
        Rect(canvas, Header, Ruler - 1, Width, Ruler, Ui.Line);
        var committedSelection = tracks.SelectMany(track => track.Rows("clips"))
            .FirstOrDefault(clip => clip.Text("id") == screen.SelectedLayer);
        if ((preview == null ? committedSelection : pressed) is { } selectedClip)
        {
            var left = TimeX(preview?.Start.Seconds ?? selectedClip["start"].Seconds());
            var right = TimeX(preview?.End.Seconds ?? selectedClip["end"].Seconds());
            Rect(canvas, left, 0, left + Ui.Unit(2), Height, startColor);
            Rect(canvas, right, 0, right + Ui.Unit(2), Height, endColor);
        }
        var head = TimeX(Host.PositionSeconds);
        if (head >= Header)
        {
            Rect(canvas, head - 1, 0, head + 1, Height, WorkbenchDesign.Color("warning", Ui.Dark));
        }
        if (classicStart is { } start)
        {
            var x = TimeX(start.Seconds);
            for (var y = Ruler; y < Height; y += Ui.Unit(8))
            {
                Rect(canvas, x, y, x + Ui.Unit(1), Math.Min(y + Ui.Unit(4), Height), Color.Cyan);
            }
        }
        if ((markerPreview?.Target ?? preview?.Target) is { } snapTarget)
        {
            DrawSnapGuide(canvas, TimeX(snapTarget.Seconds));
        }
        if (hoverX > Header && Hit(hoverX, hoverY) is { } hoverClip)
        {
            var atEdge = ClipEdge(hoverClip, hoverX) != "move";
            Text(canvas, atEdge ? "↔" : "✥", hoverX + Ui.Unit(7), hoverY - Ui.Unit(6), Ui.Foreground, 13);
        }
        if (preview is { } placement && pressed is { } dragged && Show("TimelineDragOffsetTooltipEnabled", true))
        {
            var offset = edge == "end"
                ? placement.End - EditingTimestamp.From(dragged["end"])
                : placement.Start - EditingTimestamp.From(dragged["start"]);
            DrawDragOffset(canvas, offset.Seconds);
        }
        canvas.Restore();
        Rect(canvas, 0, 0, Header, Ruler, Ui.Inset);
        Text(canvas, Ui.L("轨道"), Ui.Unit(10), Ui.Unit(17), Ui.Secondary);
        if (AudioHeight > 0)
        {
            canvas.Save();
            canvas.ClipRect(0, Ruler, Header, Ruler + Math.Max(0, AudioHeight - verticalOffset));
            var audioTop = Ruler - verticalOffset;
            Rect(canvas, 0, audioTop, Header, audioTop + AudioHeight, Ui.Inset);
            DrawAudioTrackHeader(canvas, AudioTrackKind.SPECTROGRAM);
            DrawAudioTrackHeader(canvas, AudioTrackKind.WAVEFORM);
            canvas.Restore();
        }
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var y = TrackY(i);
            var rowHeight = RowHeight(track);
            if (y >= Height || y + rowHeight <= Ruler)
            {
                continue;
            }
            canvas.Save();
            canvas.ClipRect(0, Math.Max(y, Ruler), Header, y + rowHeight);
            var id = track.Text("id");
            var isVisible = visible?.Contains(id) != false;
            var prefix = !isVisible ? "○  " : HasMarkers(track) ? collapsed.Contains(id) ? "›  " : "⌄  " : "";
            Rect(canvas, 0, y, Header, y + rowHeight, id == screen.SelectedTrack ? Ui.Panel : Ui.Inset);
            Rect(canvas, 0, y + rowHeight - 1, Header, y + rowHeight, Ui.Line);
            Text(canvas, prefix + track.Text("name"), Ui.Unit(8), y + Ui.Unit(21), TrackTint(i, isVisible));
            canvas.Restore();
        }
        Rect(canvas, Header - 1, 0, Header + 1, Height, Ui.Line);
        if (Host.IsPlaying)
        {
            if (follow && !moved && !rangeGesture && global::Android.OS.SystemClock.UptimeMillis() >= userNavigatedUntil &&
                (head < Header || head > Header + (Width - Header) * .9))
            {
                origin = Math.Clamp(Host.PositionSeconds - Math.Max(0, (Width - Header) / Scale) * 0.15, 0, MaximumOrigin);
                RefreshGraph();
            }
            PostInvalidateDelayed(33);
        }
        else
        {
            PostInvalidateDelayed(200);
        }
    }

    private Color TrackTint(int index, bool visible)
    {
        var tint = index % 2 == 0 ? Ui.Accent : WorkbenchDesign.Color("secondaryTrack", Ui.Dark);
        return visible ? tint : WorkbenchUi.WithOpacity(tint, .45f);
    }

    private void DrawClip(Canvas canvas, JsonObject clip, float left, float right, float y, Color tint, bool selected)
    {
        var top = y + Ui.Unit(3);
        var bottom = y + ClipHeight - Ui.Unit(3);
        var corners = Ui.Unit(4);
        paint.Color = selected ? selectedColor : inactiveColor;
        canvas.DrawRoundRect(left, top, right, bottom, corners, corners, paint);
        paint.Color = WorkbenchUi.WithOpacity(tint, selected ? 1 : .43f);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = Ui.Unit(selected ? 1.5f : 1);
        canvas.DrawRoundRect(left, top, right, bottom, corners, corners, paint);
        paint.SetStyle(Paint.Style.Fill);
        if (right - left <= Ui.Unit(12))
        {
            return;
        }
        canvas.Save();
        canvas.ClipRect(Math.Max(Header, left + Ui.Unit(2)), top, right - Ui.Unit(2), bottom);
        var title = subtitleTitles.GetValueOrDefault(clip.Text("subtitleId")) ?? clip.Text("name");
        Text(canvas, title, Math.Max(Header, left) + Ui.Unit(5), y + Ui.Unit(20), Ui.Foreground, 11);
        canvas.Restore();
    }

    private void DrawMarker(Canvas canvas, float x, float y, Color tint)
    {
        if (x < Header || x > Width)
        {
            return;
        }
        var radius = Ui.Unit(4);
        using var diamond = new Android.Graphics.Path();
        diamond.MoveTo(x, y - radius);
        diamond.LineTo(x + radius, y);
        diamond.LineTo(x, y + radius);
        diamond.LineTo(x - radius, y);
        diamond.Close();
        paint.Color = tint;
        canvas.DrawPath(diamond, paint);
    }

    private void DrawSnapGuide(Canvas canvas, float x)
    {
        if (x < Header || x > Width || Height <= Ruler + Ui.Unit(2))
        {
            return;
        }
        var radius = Ui.Unit(2);
        var top = Ruler + Ui.Unit(1);
        var bottom = Height - Ui.Unit(1);
        var fill = WorkbenchDesign.Color("timelineSnapFill", Ui.Dark);
        Rect(canvas, x - radius, top, x + radius, bottom,
            WorkbenchUi.WithOpacity(fill, WorkbenchDesign.Metric("timelineSnapOpacity")));
        paint.Color = WorkbenchDesign.Color("timelineSnapBorder", Ui.Dark);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = Ui.Unit(1.5f);
        canvas.DrawRect(x - radius, top, x + radius, bottom, paint);
        paint.SetStyle(Paint.Style.Fill);
    }

    private void DrawAudio(Canvas canvas)
    {
        canvas.Save();
        canvas.ClipRect(Header, Ruler, Width, Ruler + Math.Max(0, AudioHeight - verticalOffset));
        var top = Ruler - verticalOffset;
        Rect(canvas, Header, top, Width, top + AudioHeight, Ui.Inset);
        DrawBand(spectrumBitmap, top, SpectrumHeight);
        DrawBand(audioBitmap, top + SpectrumHeight, WaveHeight);
        canvas.Restore();
        void DrawBand(Bitmap? bitmap, float start, float height)
        {
            if (bitmap == null || height <= 0)
            {
                if (height > 0)
                {
                    Rect(canvas, Header, start + height - 1, Width, start + height, Ui.Line);
                }
                return;
            }
            audioBounds.Set(TimeX(graphStart), start, TimeX(graphEnd), start + height);
            paint.Color = Color.White;
            canvas.DrawBitmap(bitmap, null, audioBounds, paint);
            Rect(canvas, Header, start + height - 1, Width, start + height, Ui.Line);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ResetAudioTrackResize();
            screen.AudioTrackHeights.Changed -= OnAudioTrackHeightsChanged;
            graphDisposed = true;
            ++graphVersion;
            audioBitmap?.Dispose();
            spectrumBitmap?.Dispose();
            paint.Dispose();
            audioBounds.Dispose();
        }
        base.Dispose(disposing);
    }

    internal View HeaderView()
    {
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Ui.Unit(12), 0, Ui.Unit(12), 0);
        row.SetBackgroundColor(Ui.Inset);
        row.AddView(Ui.Icon("timeline", Ui.Foreground, 19), Ui.Unit(21), -1);
        row.AddView(Ui.Label(Ui.L("时间线"), 15, true), WorkbenchUi.Grow(true));
        var buttonSize = WorkbenchToolbarButton.Size(Ui);
        row.AddView(Ui.ToolbarButton("缩小时间线", "minus", () => ZoomTo(zoom / 1.4)), buttonSize, buttonSize);
        scaleLabel = Ui.Label("", 12);
        scaleLabel.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
        scaleLabel.SetTextColor(Ui.Secondary);
        row.AddView(scaleLabel, -2, -1);
        row.AddView(Ui.ToolbarButton("放大时间线", "plus", () => ZoomTo(zoom * 1.4)), buttonSize, buttonSize);
        UpdateScaleLabel();
        return row;
    }

    private void ZoomTo(double requested, double? anchor = null, float? x = null, bool persist = true)
    {
        DelayPlaybackFollow();
        var head = TimeX(Host.PositionSeconds);
        var focus = x ?? (head >= Header && head <= Width ? head : (Header + Width) / 2);
        var time = anchor ?? ProjectTime(focus);
        zoom = Math.Clamp(requested, MINIMUM_SCALE, MAXIMUM_SCALE);
        origin = Math.Clamp(time - (focus - Header) / Scale, 0, MaximumOrigin);
        UpdateScaleLabel();
        RefreshGraph();
        Invalidate();
        if (persist)
        {
            SaveViewport();
        }
    }

    private void UpdateScaleLabel()
    {
        if (scaleLabel != null)
        {
            scaleLabel.Text = zoom.ToString(zoom < 1 ? "0.##" : "0", CultureInfo.CurrentCulture) + " px/s";
        }
    }

    internal View Tools(bool vertical = false)
    {
        var row = Ui.Stack(!vertical);
        row.SetGravity(vertical ? GravityFlags.CenterHorizontal : GravityFlags.CenterVertical);
        row.SetBackgroundColor(Ui.Inset);
        var padding = Ui.Unit(3);
        row.SetPadding(vertical ? 0 : padding, vertical ? padding : 0, vertical ? 0 : padding, vertical ? padding : 0);
        var buttonSize = WorkbenchToolbarButton.Size(Ui);
        var spacing = WorkbenchToolbarButton.Spacing(Ui);
        void Add(string title, Action action, string symbol, bool selected = false, bool enabled = true)
        {
            var item = Ui.ToolbarButton(title, symbol, action, selected, enabled);
            var layout = new LinearLayout.LayoutParams(buttonSize, buttonSize);
            if (row.ChildCount > 0)
            {
                layout.TopMargin = vertical ? spacing : 0;
                layout.MarginStart = vertical ? 0 : spacing;
            }
            row.AddView(item, layout);
        }
        void Toggle(string title, string key, bool initial, string symbol)
        {
            Add(title, () =>
            {
                Host.Perform("setSetting", new()
                {
                    ["key"] = key,
                    ["value"] = !Show(key, initial)
                });
                Invalidate();
            }, symbol, Show(key, initial));
        }
        Add("删除片段", () => screen.EditingShortcut(16), "timelineTrash", enabled: screen.Selection.Count > 0);
        Toggle("片段边界吸附", "TimelineSnapEnabled", true, "snap");
        Toggle("按最小刻度步进", "TimelineStepEnabled", false, "ruler");
        Add("音频能量边界吸附", () =>
        {
            Host.Perform("setSetting", new() { ["key"] = "TimelineAudioSnapEnabled", ["value"] = !AudioSnap });
        }, "waveform.path", AudioSnap, Host.State.Flag("canAuditionSubtitle"));
        var koumori = Host.Settings.At("Koumori.SnapEnabled")?.GetValue<bool>() == true;
        Add("Koumori 智能吸附", () =>
        {
            Host.Perform("setSetting", new()
            {
                ["key"] = "Koumori.SnapEnabled",
                ["value"] = !koumori
            });
            if (!koumori)
            {
                Host.Perform("analyzeTiming");
            }
        }, "wand.and.stars", koumori, Host.State.Flag("canAuditionSubtitle"));
        Toggle("显示语谱能量图", "TimelineSpectrumVisible", false, "chart.bar.xaxis");
        Toggle("显示波形", "TimelineWaveformVisible", true, "waveformBars");
        Toggle("选中片段时自动定位", "TimelineAutoSeekEnabled", true, "scope");
        Add("时间线跟随播放", () =>
        {
            follow = !follow;
            Host.SetWorkspaceFollow(follow);
            screen.RequestRender();
        }, "location.viewfinder", follow);
        Add("展开所有轨道动画", () =>
        {
            collapsed.Clear();
            Host.SetWorkspaceCollapsed(collapsed);
            screen.RequestRender();
            Invalidate();
        }, "expand", enabled: collapsed.Count > 0);
        Add("折叠所有轨道动画", () =>
        {
            collapsed.UnionWith(tracks.Select(track => track.Text("id")));
            Host.SetWorkspaceCollapsed(collapsed);
            screen.RequestRender();
            Invalidate();
        }, "collapse", enabled: tracks.Any(track => !collapsed.Contains(track.Text("id")) && HasMarkers(track)));
        var classic = Show("TimelineClassicTimingEnabled", false);
        Add("经典打轴", () =>
        {
            classicStart = null;
            UpdateClassicHint();
            Host.Perform("setSetting", new() { ["key"] = "TimelineClassicTimingEnabled", ["value"] = !classic });
        }, "cursorarrow.click.2", classic);
        Add("事件后续处理器", () => screen.Settings.PostProcess(), "clock.arrow.circlepath", enabled: tracks.Any(track => track.Rows("clips").Any()));
        var toolbar = vertical ? (View)Ui.Scroll(row) : Ui.Strip(row);
        toolbar.SetBackgroundColor(Ui.Inset);
        toolbar.ContentDescription = Ui.L("时间线工具栏");
        return toolbar;
    }

    internal View ClassicHint()
    {
        classicHint = Ui.Label("", 11);
        classicHint.SetTextColor(Ui.Accent);
        classicHint.SetBackgroundColor(Ui.Inset);
        classicHint.SetPadding(Ui.Unit(9), Ui.Unit(4), Ui.Unit(9), Ui.Unit(4));
        UpdateClassicHint();
        return classicHint;
    }

    private void UpdateClassicHint()
    {
        if (classicHint is { } hint)
        {
            hint.Visibility = Show("TimelineClassicTimingEnabled", false) ? ViewStates.Visible : ViewStates.Gone;
            hint.Text = classicStart is { } start ? $"{Ui.L("起点")} {start.Display()} · {Ui.L("点选时间终点")}" : Ui.L("点选时间起点");
        }
    }

    public override bool OnHoverEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return false;
        }
        hoverX = e.ActionMasked == MotionEventActions.HoverExit ? -1 : e.GetX();
        hoverY = e.GetY();
        Invalidate();
        return base.OnHoverEvent(e);
    }

    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (e?.ActionMasked == MotionEventActions.Scroll)
        {
            DelayPlaybackFollow();
            var horizontal = e.GetAxisValue(Axis.Hscroll);
            var vertical = e.GetAxisValue(Axis.Vscroll);
            origin = Math.Clamp(origin - (horizontal != 0 ? horizontal : vertical) * Ui.Unit(80) / Scale, 0, MaximumOrigin);
            SaveViewport();
            RefreshGraph();
            Invalidate();
            return true;
        }
        return base.OnGenericMotionEvent(e);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null)
        {
            return false;
        }
        if (HandleAudioTrackResize(e))
        {
            return true;
        }
        var x = e.GetX();
        var y = e.GetY();
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                RequestFocus();
                Parent?.RequestDisallowInterceptTouchEvent(true);
                downX = dragX = x;
                downY = dragY = y;
                downOrigin = origin;
                downVertical = verticalOffset;
                moved = hadPinch = menuOpened = false;
                pinchWidth = 0;
                EndRangeGesture();
                var inRuler = x >= Header && y >= 0 && y < Ruler;
                var isTouch = e.GetToolType(0) == MotionEventToolType.Finger;
                fingerGesture = isTouch;
                if (inRuler && !isTouch && (e.MetaState & MetaKeyStates.ShiftOn) != 0)
                {
                    BeginRangeGesture(x, fromMouse: true);
                }
                var markerHit = MarkerHit(x, y);
                pressed = markerHit?.Clip ?? Hit(x, y);
                marker = markerHit?.Key;
                dragTrack = null;
                dragOffsetAnchor = null;
                editsPressedClip = pressed != null && CanDragClip(pressed);
                if (editsPressedClip && pressed != null)
                {
                    dragBoundaries = Boundaries(pressed.Text("id"));
                    edge = ClipEdge(pressed, x, forFinger: isTouch);
                    dragTrack = pressed.Text("trackId");
                    trimBoundary = FindTrimBoundary(pressed);
                    if (marker is null && TrackAt(y) is { } track)
                    {
                        var start = TimeX(pressed["start"].Seconds());
                        var left = Math.Max(Header, start);
                        var right = Math.Min(Width, Math.Max(start + Ui.Unit(5), TimeX(pressed["end"].Seconds())));
                        var leading = edge == "start" || edge == "move" && x < (left + right) / 2;
                        var top = Math.Max(Ruler, TrackY(Array.IndexOf(tracks, track)) + Ui.Unit(2));
                        dragOffsetAnchor = (leading ? left : right, top, leading);
                    }
                }
                var eventTime = e.DownTime;
                lastDownTime = eventTime;
                PostDelayed(() =>
                {
                    if (lastDownTime != eventTime || hadPinch || moved || !IsAttachedToWindow)
                    {
                        return;
                    }
                    if (inRuler)
                    {
                        if (isTouch)
                        {
                            BeginRangeGesture(downX, fromMouse: false);
                            Invalidate();
                        }
                        return;
                    }
                    menuOpened = true;
                    Ui.Run(() =>
                    {
                        if (Hit(downX, downY) is { } clip)
                        {
                            screen.ClipMenu(clip);
                        }
                        else if (TrackAt(downY) is { } track)
                        {
                            var start = downX >= Header && TrackAt(downY, clipsOnly: true) != null
                                ? EditingTimestamp.FromSeconds(ProjectTime(downX)) : (EditingTimestamp?)null;
                            screen.TrackMenu(track, start);
                        }
                    });
                }, ViewConfiguration.LongPressTimeout);
                break;
            case MotionEventActions.PointerDown:
            case MotionEventActions.Move when e.PointerCount >= 2:
                if (e.PointerCount < 2)
                {
                    break;
                }
                var center = (e.GetX(0) + e.GetX(1)) / 2;
                var dx = e.GetX(0) - e.GetX(1);
                var dy = e.GetY(0) - e.GetY(1);
                var distance = Math.Max(1, (float)Math.Sqrt(dx * dx + dy * dy));
                if (pinchWidth <= 0)
                {
                    pinchWidth = distance;
                    pinchTime = ProjectTime(Math.Clamp(center, Header, Math.Max(Header, Width)));
                    pinchZoom = zoom;
                    hadPinch = true;
                    EndRangeGesture();
                    pressed = null;
                    marker = null;
                }
                DelayPlaybackFollow();
                ZoomTo(pinchZoom * distance / pinchWidth, pinchTime, Math.Clamp(center, Header, Math.Max(Header, Width)), persist: false);
                break;
            case MotionEventActions.PointerUp when e.PointerCount == 2:
                var remaining = e.ActionIndex == 0 ? 1 : 0;
                downX = e.GetX(remaining);
                downY = e.GetY(remaining);
                downOrigin = origin;
                downVertical = verticalOffset;
                pinchWidth = 0;
                break;
            case MotionEventActions.Move:
                if (menuOpened)
                {
                    break;
                }
                dragX = x;
                dragY = y;
                if (!moved && Math.Abs(x - downX) + Math.Abs(y - downY) > Ui.Unit(5))
                {
                    moved = true;
                }
                if (!moved)
                {
                    break;
                }
                DelayPlaybackFollow();
                if (rangeGesture)
                {
                    rangeDraft = PlaybackSpan.Between(rangeAnchor, SelectionTime(x));
                }
                else if (!editsPressedClip || pressed == null)
                {
                    origin = Math.Clamp(downOrigin - (x - downX) / Scale, 0, MaximumOrigin);
                    verticalOffset = Math.Clamp(downVertical - (y - downY), 0, MaximumVertical);
                    RefreshGraph();
                }
                else if (marker == null && edge == "move" && TrackAt(y) is { } target)
                {
                    dragTrack = target.Text("id");
                }
                break;
            case MotionEventActions.Up:
                lastDownTime = -1;
                if (hadPinch || moved && (!editsPressedClip || pressed == null) && !rangeGesture)
                {
                    SaveViewport();
                }
                if (!menuOpened && !hadPinch)
                {
                    if (rangeGesture)
                    {
                        var endpoint = SelectionTime(x);
                        var selection = moved ? PlaybackSpan.Between(rangeAnchor, endpoint) :
                            rangeClickUsesPlayhead ? PlaybackSpan.Between(rangePlayhead, endpoint) : null;
                        if (selection is { } span)
                        {
                            Host.SetTimelineSelection(span);
                        }
                    }
                    else
                    {
                        Ui.Run(() => Finish(x, y));
                    }
                }
                goto case MotionEventActions.Cancel;
            case MotionEventActions.Cancel:
                lastDownTime = -1;
                EndRangeGesture();
                pressed = null;
                marker = null;
                dragTrack = null;
                trimBoundary = null;
                editsPressedClip = false;
                moved = hadPinch = false;
                Parent?.RequestDisallowInterceptTouchEvent(false);
                break;
        }
        Invalidate();
        return true;
    }

    private long lastDownTime = -1;

    private double SelectionTime(float x) => Math.Clamp(Stepped(ProjectTime(Math.Clamp(x, Header, Math.Max(Header, Width)))).Seconds,
        0, Math.Max(0, LastTime));

    private void BeginRangeGesture(float x, bool fromMouse)
    {
        rangeGesture = true;
        rangeClickUsesPlayhead = fromMouse;
        rangeAnchor = SelectionTime(x);
        rangePlayhead = Math.Clamp(Host.PositionSeconds, 0, Math.Max(0, LastTime));
        DelayPlaybackFollow();
    }

    private void EndRangeGesture()
    {
        rangeGesture = false;
        rangeDraft = null;
    }

    private void DrawTimelineSelection(Canvas canvas)
    {
        if ((rangeDraft ?? Host.TimelineSelection) is not { } selection)
        {
            return;
        }
        var start = TimeX(selection.Start);
        var end = TimeX(selection.End);
        if (end <= Header || start >= Width)
        {
            return;
        }
        var cap = Ui.Unit(1);
        var color = Ui.Accent;
        Rect(canvas, start, 0, end, Height,
            WorkbenchUi.WithOpacity(color, WorkbenchDesign.Metric("timelineSelectionOpacity")));
        Rect(canvas, start - cap / 2, 0, start + cap / 2, Height, color);
        Rect(canvas, end - cap / 2, 0, end + cap / 2, Height, color);
    }

    private void DrawDragOffset(Canvas canvas, double seconds)
    {
        if (dragOffsetAnchor is not { } anchor)
        {
            return;
        }

        var milliseconds = (long)Math.Round(seconds * 1_000, MidpointRounding.AwayFromZero);
        var magnitude = Math.Abs(milliseconds);
        var sign = milliseconds switch { < 0 => "-", > 0 => "+", _ => "" };
        var hours = magnitude / 3_600_000;
        var minutes = magnitude / 60_000 % 60;
        var wholeSeconds = magnitude / 1_000 % 60;
        var fraction = magnitude % 1_000;
        var label = magnitude switch
        {
            < 1_000 => FormattableString.Invariant($"{sign}{magnitude}ms"),
            < 60_000 => FormattableString.Invariant($"{sign}{wholeSeconds}.{fraction:000}s"),
            < 3_600_000 => FormattableString.Invariant($"{sign}{minutes}:{wholeSeconds:00}.{fraction:000}"),
            _ => FormattableString.Invariant($"{sign}{hours}:{minutes:00}:{wholeSeconds:00}.{fraction:000}")
        };
        var inset = Ui.Unit(4);
        var padding = Ui.Unit(7);
        var height = Ui.Unit(22);
        paint.TextSize = Ui.Unit(12);
        paint.SetTypeface(Typeface.Monospace);
        var textWidth = paint.MeasureText(label);
        var availableWidth = Width - Header - inset * 2;
        if (textWidth + padding * 2 > availableWidth)
        {
            return;
        }
        var width = Math.Min(availableWidth, Math.Max(paint.MeasureText("-00:00:00.000"), textWidth) + padding * 2);
        var minLeft = Header + inset;
        var maxLeft = Math.Max(minLeft, Width - inset - width);
        var left = Math.Clamp(anchor.Leading ? anchor.X : anchor.X - width, minLeft, maxLeft);
        var top = Math.Max(inset, anchor.Y - height - inset);
        paint.Color = Ui.Panel;
        canvas.DrawRoundRect(left, top, left + width, top + height, padding, padding, paint);
        var textX = anchor.Leading ? left + padding : left + width - padding - textWidth;
        Text(canvas, label, textX, top + (height - paint.Ascent() - paint.Descent()) / 2, Ui.Foreground, 12, true);
    }

    private void DelayPlaybackFollow() => userNavigatedUntil = global::Android.OS.SystemClock.UptimeMillis() + 2_000;

    private double RulerInterval
    {
        get
        {
            var target = 64 / zoom;
            var power = Math.Pow(10, Math.Floor(Math.Log10(target)));
            return new[] { 1d, 2, 5, 10 }.First(value => value * power >= target) * power;
        }
    }

    private EditingTimestamp Stepped(double time)
    {
        if (Show("TimelineStepEnabled", false))
        {
            var step = RulerInterval / 5;
            time = Math.Round(time / step, MidpointRounding.AwayFromZero) * step;
        }
        return EditingTimestamp.FromSeconds(Math.Clamp(time, 0, LastTime));
    }

    private static double[] ReadModelBoundaries(JsonObject state, string kind)
    {
        return (state["snapBoundaries"]?[kind] as JsonArray ?? []).Select(value => value!.GetValue<double>()).ToArray();
    }

    private static T? Closest<T>(T[] points, double time, double tolerance, Func<T, double> seconds) where T : struct
    {
        var low = 0;
        var high = points.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (seconds(points[middle]) < time)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        var previous = low > 0 ? time - seconds(points[low - 1]) : double.PositiveInfinity;
        var next = low < points.Length ? seconds(points[low]) - time : double.PositiveInfinity;
        if (previous <= next && previous <= tolerance)
        {
            return points[low - 1];
        }
        return next <= tolerance ? points[low] : null;
    }

    private EditingTimestamp? Snap(double time, string? kind = null, bool dragging = false)
    {
        var tolerance = Math.Min(.25, 10 / zoom);
        var nearest = Show("TimelineSnapEnabled", true)
            ? Closest(dragging ? dragBoundaries : clipBoundaries, time, tolerance, point => point.Seconds)
            : null;
        if (kind != null && Host.Settings.At("Koumori.SnapEnabled")?.GetValue<bool>() == true)
        {
            var configured = Math.Clamp(Host.Settings["Koumori"].Number("MaximumSnapMilliseconds", 250), 1, 1000);
            var maximum = Math.Min(configured / 1000, 8 / zoom);
            var model = Closest(kind == "start" ? modelStarts : modelEnds, time, maximum, point => point);
            if (model is >= 0 && (nearest is null || Math.Abs(model.Value - time) < Math.Abs(nearest.Value.Seconds - time)))
            {
                nearest = EditingTimestamp.FromSeconds(model.Value);
            }
        }
        if (nearest != null || !AudioSnap || tolerance < energyPeakSeconds / 2)
        {
            return nearest;
        }
        var energy = Closest(energyBoundaries, time, tolerance, point => point.Seconds);
        return energy is { } boundary && boundary.CompareTo(EditingTimestamp.Zero) >= 0 ? boundary : null;
    }

    private (EditingTimestamp Time, EditingTimestamp? Target) Snapped(double time, string? kind = null, bool dragging = false)
    {
        var safe = Math.Clamp(time, 0, LastTime);
        var target = Snap(safe, kind, dragging);
        return (target ?? Stepped(safe), target);
    }

    private EditingTimestamp? FindTrimBoundary(JsonObject clip)
    {
        var trackId = clip.Text("trackId");
        if (edge == "move" || tracks.FirstOrDefault(row => row.Text("id") == trackId)?["clips"] is not JsonArray clips)
        {
            return null;
        }
        var id = clip.Text("id");
        var startEdge = edge == "start";
        for (var index = 0; index < clips.Count; index++)
        {
            if (clips[index].Text("id") == id)
            {
                var neighbor = startEdge ? index - 1 : index + 1;
                return neighbor >= 0 && neighbor < clips.Count
                    ? EditingTimestamp.From(clips[neighbor]?[startEdge ? "end" : "start"])
                    : null;
            }
        }
        return null;
    }

    private (EditingTimestamp Time, EditingTimestamp? Target) SnappedTrim(double time, bool startEdge, bool subtitle)
    {
        if (trimBoundary is { } boundary && (startEdge ? time <= boundary.Seconds : time >= boundary.Seconds))
        {
            return (boundary, null);
        }
        var placement = Snapped(time, subtitle ? startEdge ? "start" : "end" : null, true);
        if (trimBoundary is { } limit && (startEdge ? placement.Time.CompareTo(limit) < 0 : placement.Time.CompareTo(limit) > 0))
        {
            return (limit, null);
        }
        return placement;
    }

    private (EditingTimestamp Start, EditingTimestamp End, bool AnchorsEnd, EditingTimestamp? Target, string Track)? TimingDrag(float x, float y)
    {
        if (pressed == null)
        {
            return null;
        }
        var originalStart = EditingTimestamp.From(pressed["start"]);
        var originalEnd = EditingTimestamp.From(pressed["end"]);
        var track = pressed.Text("trackId");
        var length = originalEnd - originalStart;
        var millisecond = new EditingTimestamp(1, 1_000);
        var minimum = length.CompareTo(millisecond) < 0 ? length : millisecond;
        var subtitle = pressed["subtitleId"] != null;
        var delta = (x - downX) / Scale;
        var (start, end, anchorsEnd, target) = edge switch
        {
            "start" => TrimStart(),
            "end" => TrimEnd(),
            _ => Move()
        };
        if (edge == "move" && target != null && tracks.FirstOrDefault(row => row.Text("id") == track) is { } targetTrack)
        {
            var pressedId = pressed.Text("id");
            if (targetTrack.Rows("clips").Any(clip => clip.Text("id") != pressedId
                && start.CompareTo(EditingTimestamp.From(clip["end"])) < 0
                && end.CompareTo(EditingTimestamp.From(clip["start"])) > 0))
            {
                target = null;
            }
        }
        return (start, end, anchorsEnd, target, track);

        (EditingTimestamp, EditingTimestamp, bool, EditingTimestamp?) TrimStart()
        {
            var time = fingerGesture ? originalStart.Seconds + delta : ProjectTime(x);
            var (anchor, snap) = SnappedTrim(time, startEdge: true, subtitle: subtitle);
            var maximum = originalEnd - minimum;
            return anchor.CompareTo(maximum) <= 0 ? (anchor, originalEnd, false, snap) : (maximum, originalEnd, false, null);
        }

        (EditingTimestamp, EditingTimestamp, bool, EditingTimestamp?) TrimEnd()
        {
            var time = fingerGesture ? originalEnd.Seconds + delta : ProjectTime(x);
            var (anchor, snap) = SnappedTrim(time, startEdge: false, subtitle: subtitle);
            var lower = originalStart + minimum;
            return anchor.CompareTo(lower) >= 0 ? (originalStart, anchor, true, snap) : (originalStart, lower, true, null);
        }

        (EditingTimestamp, EditingTimestamp, bool, EditingTimestamp?) Move()
        {
            track = TrackAt(y).Text("id", dragTrack ?? track);
            var position = Math.Max(0, originalStart.Seconds + delta);
            var startTarget = Snap(position, subtitle ? "start" : null, true);
            var endTarget = Snap(position + length.Seconds, subtitle ? "end" : null, true);
            if (endTarget is { } alignedEnd && (startTarget == null || Math.Abs(alignedEnd.Seconds - length.Seconds - position)
                < Math.Abs(startTarget.Value.Seconds - position)))
            {
                return alignedEnd.CompareTo(length) >= 0 ? (alignedEnd - length, alignedEnd, true, endTarget)
                    : (EditingTimestamp.Zero, length, false, null);
            }
            var from = startTarget ?? Stepped(position);
            return (from, from + length, false, startTarget);
        }
    }

    private (EditingTimestamp Time, EditingTimestamp? Target) MarkerTime(JsonObject clip, float x)
    {
        var start = EditingTimestamp.From(clip["start"]);
        var end = EditingTimestamp.From(clip["end"]);
        var placement = Snapped(ProjectTime(x), dragging: true);
        if (placement.Time.CompareTo(start) < 0)
        {
            return (start, null);
        }
        return placement.Time.CompareTo(end) > 0 ? (end, null) : placement;
    }

    private void Finish(float x, float y)
    {
        if (!moved)
        {
            if (x < Header)
            {
                if (TrackAt(y) is { } track)
                {
                    var id = track.Text("id");
                    if (x <= Ui.Unit(21) && HasMarkers(track))
                    {
                        if (!collapsed.Add(id))
                        {
                            collapsed.Remove(id);
                        }
                        verticalOffset = Math.Clamp(verticalOffset, 0, MaximumVertical);
                        Host.SetWorkspaceCollapsed(collapsed);
                    }
                    else
                    {
                        screen.SelectedTrack = id;
                        screen.SelectedCue = null;
                        screen.SelectedLayer = null;
                        screen.Selection.Clear();
                    }
                    screen.RequestRender();
                }
                return;
            }
            var classic = Show("TimelineClassicTimingEnabled", false);
            if (pressed == null && (Host.TimelineSelection != null || y < Ruler))
            {
                Host.ClearTimelineSelectionAndSeek(Stepped(ProjectTime(x)).Seconds);
            }
            else if (pressed != null && marker != null)
            {
                screen.Select(pressed, Show("TimelineAutoSeekEnabled", true));
                FinishSeek(EditingTimestamp.From(marker["time"]), classic);
            }
            else if (pressed != null && !classic)
            {
                screen.Select(pressed, Show("TimelineAutoSeekEnabled", true));
                PerformClick();
            }
            else
            {
                var kind = classic ? classicStart == null ? "start" : "end" : null;
                FinishSeek(Snapped(ProjectTime(x), kind).Time, classic);
            }
            return;
        }
        if (!editsPressedClip || pressed == null || !CanDragClip(pressed))
        {
            return;
        }
        if (!fingerGesture && (marker != null || pressed.Text("id") != screen.SelectedLayer))
        {
            screen.Select(pressed, Show("TimelineAutoSeekEnabled", true));
        }
        if (marker != null)
        {
            var time = MarkerTime(pressed, x).Time;
            if (time.CompareTo(EditingTimestamp.From(marker["time"])) == 0)
            {
                return;
            }
            var change = marker.DeepClone().AsObject();
            change["layerId"] = pressed.Text("id");
            change["newTime"] = time.Write();
            Ui.Command("sceneMoveKey", change);
            return;
        }
        if (TimingDrag(x, y) is not { } timing || timing.End.CompareTo(timing.Start) <= 0)
        {
            return;
        }
        if (timing.Track == pressed.Text("trackId") && timing.Start.CompareTo(EditingTimestamp.From(pressed["start"])) == 0
            && timing.End.CompareTo(EditingTimestamp.From(pressed["end"])) == 0)
        {
            return;
        }
        var move = edge == "move";
        var changeTiming = new JsonObject
        {
            ["id"] = pressed.Text("id"),
            ["trackId"] = timing.Track,
            ["isEnabled"] = move
        };
        if (!move || !timing.AnchorsEnd)
        {
            changeTiming["start"] = timing.Start.Write();
        }
        if (!move || timing.AnchorsEnd)
        {
            changeTiming["end"] = timing.End.Write();
        }
        if (!Ui.Command("updateLayerTiming", changeTiming).Flag("clipEditRejected"))
        {
            screen.SelectedTrack = timing.Track;
        }
    }

    private void FinishSeek(EditingTimestamp time, bool classic)
    {
        Host.Seek(time.Seconds);
        if (!classic)
        {
            return;
        }
        if (classicStart is not { } first)
        {
            classicStart = time;
            UpdateClassicHint();
            return;
        }
        var (start, end) = first.CompareTo(time) <= 0 ? (first, time) : (time, first);
        if ((end - start).CompareTo(new EditingTimestamp(1, 1_000)) < 0)
        {
            return;
        }
        if (screen.Cue is { } cue)
        {
            var result = Ui.Command("updateLayerTiming", new()
            {
                ["id"] = cue.Text("layerId"),
                ["trackId"] = screen.SelectedTrack,
                ["start"] = start.Write(),
                ["end"] = end.Write(),
                ["isEnabled"] = false
            });
            if (result.Flag("clipEditRejected"))
            {
                return;
            }
        }
        else
        {
            var result = Ui.Command("appendCue", new()
            {
                ["trackId"] = screen.SelectedTrack,
                ["start"] = start.Write(),
                ["end"] = end.Write(),
                ["text"] = ""
            });
            if (result.Flag("clipEditRejected"))
            {
                return;
            }
        }
        classicStart = null;
        UpdateClassicHint();
    }
}
