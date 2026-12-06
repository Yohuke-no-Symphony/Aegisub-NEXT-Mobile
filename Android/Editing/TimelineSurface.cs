using Android.Graphics;
using Android.Views;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TimelineSurface : View
{
    private readonly WorkbenchScreen screen;
    private readonly Paint paint = new(PaintFlags.AntiAlias);
    private readonly Dictionary<string, string> subtitleTitles = new(StringComparer.Ordinal);
    private JsonObject[] tracks = [];
    private EditingTimestamp[] clipBoundaries = [];
    private EditingTimestamp[] dragBoundaries = [];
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
    private const double MINIMUM_SCALE = 1d / 60;
    private const double MAXIMUM_SCALE = 48_000;
    private double zoom = 45;
    private TextView? scaleLabel;
    private bool audioSnap;
    private bool follow = true;
    private float verticalOffset;
    private float downX;
    private float downY;
    private double downOrigin;
    private float downVertical;
    private float pinchWidth;
    private double pinchZoom;
    private double pinchTime;
    private bool hadPinch;
    private bool moved;
    private bool menuOpened;
    private float dragX;
    private float dragY;
    private float hoverX = -1;
    private float hoverY = -1;
    private JsonObject? pressed;
    private JsonObject? marker;
    private string edge = "";
    private double? classicStart;
    private long graphVersion;
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private float Header => Math.Min(Ui.Unit(112), Math.Max(Ui.Unit(60), Width * .16f));
    private float Ruler => Ui.Unit(27);
    private float ClipHeight => Ui.Unit(34);
    private float MarkerHeight => Ui.Unit(21);
    private float WaveHeight => Show("TimelineWaveformVisible", true) ? Ui.Unit(44) : 0;
    private float SpectrumHeight => Show("TimelineSpectrumVisible", false) ? Ui.Unit(68) : 0;
    private float AudioHeight => WaveHeight + SpectrumHeight;
    private float TrackTop => Ruler + AudioHeight;
    private double Scale => Ui.Activity.Resources!.DisplayMetrics!.Density * zoom;
    private bool Show(string key, bool fallback) => Host.Settings.Flag(key, fallback);

    internal TimelineSurface(WorkbenchScreen screen) : base(screen.Ui.Activity)
    {
        this.screen = screen;
        ContentDescription = Ui.L("时间线");
        Focusable = true;
        Clickable = true;
    }

    internal void ResetViewport()
    {
        origin = 0;
        verticalOffset = 0;
        zoom = 45;
        collapsed.Clear();
        classicStart = null;
        UpdateScaleLabel();
    }

    internal void RefreshData()
    {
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
        if (pressed != null)
        {
            dragBoundaries = Boundaries(pressed.Text("id"));
        }
        origin = Math.Clamp(origin, 0, MaximumOrigin);
        verticalOffset = Math.Clamp(verticalOffset, 0, MaximumVertical);
        selectedColor = SettingColor("TimelineClips.SelectedClip", "#4568DCB8");
        inactiveColor = SettingColor("TimelineClips.InactiveClip", "#8490A033");
        startColor = SettingColor("TimelineClips.StartLine", "#75D4A4");
        endColor = SettingColor("TimelineClips.EndLine", "#EB8795");
        RefreshGraph();
        Invalidate();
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
            var shift = Host.State["media"]?["playbackOrigin"].Seconds() ?? 0;
            var request = new JsonObject
            {
                ["kind"] = "audioGraph",
                ["start"] = start + shift,
                ["end"] = end + shift,
                ["width"] = Math.Min(768, Math.Max(1, Width - (int)Header))
            };
            var graph = await Task.Run(() => Host.Query(request));
            if (version != graphVersion || graphDisposed || !IsAttachedToWindow)
            {
                return;
            }
            peaks = graph["peaks"] as JsonArray;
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
        }
        catch (ObjectDisposedException)
        {
            peaks = null;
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
    private JsonObject? TrackAt(float y)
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
                return track;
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
        return track.Rows("clips").LastOrDefault(clip => x >= TimeX(clip["start"].Seconds()) - Ui.Unit(3) && x <= TimeX(clip["end"].Seconds()) + Ui.Unit(3));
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

    private void Text(Canvas canvas, string text, float x, float y, Color color, int size = 12)
    {
        paint.Color = color;
        paint.TextSize = Ui.Unit(size);
        canvas.DrawText(text, x, y, paint);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        canvas.DrawColor(Ui.Canvas);
        canvas.Save();
        canvas.ClipRect(Header, 0, Width, Height);
        DrawAudio(canvas);
        var preview = pressed != null && moved && !hadPinch && marker == null ? TimingDrag(dragX, dragY) : null;
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var y = TrackY(i);
            var rowHeight = RowHeight(track);
            if (y + rowHeight <= Ruler || y > Height)
            {
                continue;
            }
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
                var right = TimeX(clip == pressed && preview is { } end ? end.End.Seconds : clip["end"].Seconds());
                if (right < Header || left > Width)
                {
                    continue;
                }
                var selected = screen.Selection.Contains(clip.Text("id"));
                var color = selected ? selectedColor : inactiveColor;
                var top = y + Ui.Unit(6);
                var bottom = y + ClipHeight - Ui.Unit(5);
                paint.Color = color;
                canvas.DrawRoundRect(left, top, Math.Max(left + 2, right), bottom, Ui.Unit(4), Ui.Unit(4), paint);
                Rect(canvas, left, top, left + Ui.Unit(1), bottom, startColor);
                Rect(canvas, right - Ui.Unit(1), top, right, bottom, endColor);
                canvas.Save();
                canvas.ClipRect(Math.Max(Header, left), top, right, bottom);
                var title = subtitleTitles.GetValueOrDefault(clip.Text("subtitleId")) ?? clip.Text("name");
                Text(canvas, title, Math.Max(Header, left) + Ui.Unit(4), top + Ui.Unit(14), selected ? Color.White : Ui.Foreground);
                canvas.Restore();
                if (rowHeight > ClipHeight)
                {
                    foreach (var key in clip.Rows("keyframes"))
                    {
                        var x = key == marker && moved ? TimeX(MarkerTime(clip, dragX).Seconds) : TimeX(key["time"].Seconds());
                        var markerY = y + ClipHeight + MarkerHeight / 2;
                        var radius = Ui.Unit(4);
                        using var diamond = new Android.Graphics.Path();
                        diamond.MoveTo(x - radius, markerY);
                        diamond.LineTo(x, markerY - radius);
                        diamond.LineTo(x + radius, markerY);
                        diamond.LineTo(x, markerY + radius);
                        diamond.Close();
                        paint.Color = Ui.Accent;
                        canvas.DrawPath(diamond, paint);
                    }
                }
            }
            canvas.Restore();
        }
        Rect(canvas, Header, 0, Width, Ruler, Ui.Inset);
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
                Text(canvas, step >= 1 ? stamp[..stamp.IndexOf('.')] : stamp, x + Ui.Unit(4), Ui.Unit(14), Ui.Secondary, 10);
            }
            else
            {
                Rect(canvas, x, Ruler - Ui.Unit(4), x + 1, Ruler, Ui.Line);
            }
        }
        Rect(canvas, Header, Ruler - 1, Width, Ruler, Ui.Line);
        if (screen.Clip is { } selectedClip)
        {
            var left = TimeX(preview?.Start.Seconds ?? selectedClip["start"].Seconds());
            var right = TimeX(preview?.End.Seconds ?? selectedClip["end"].Seconds());
            Rect(canvas, left, 0, left + Ui.Unit(2), Height, startColor);
            Rect(canvas, right, 0, right + Ui.Unit(2), Height, endColor);
        }
        if (preview?.Target is { } snapTarget)
        {
            var snapped = TimeX(snapTarget.Seconds);
            Rect(canvas, snapped - Ui.Unit(2), Ruler, snapped + Ui.Unit(2), Height, WorkbenchUi.WithOpacity(Ui.Accent, .18f));
        }
        var head = TimeX(Host.PositionSeconds);
        if (head > Header)
        {
            Rect(canvas, head - 1, 0, head + 1, Height, WorkbenchDesign.Color("warning", Ui.Dark));
        }
        if (hoverX > Header && Hit(hoverX, hoverY) is { } hoverClip)
        {
            var atEdge = Math.Abs(hoverX - TimeX(hoverClip["start"].Seconds())) < Ui.Unit(9) || Math.Abs(hoverX - TimeX(hoverClip["end"].Seconds())) < Ui.Unit(9);
            Text(canvas, atEdge ? "↔" : "✥", hoverX + Ui.Unit(7), hoverY - Ui.Unit(6), Ui.Foreground, 13);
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
            if (SpectrumHeight > 0)
            {
                Text(canvas, Ui.L("语谱"), Ui.Unit(8), audioTop + Ui.Unit(17), Ui.Secondary, 11);
            }
            if (WaveHeight > 0)
            {
                Text(canvas, Ui.L("波形"), Ui.Unit(8), audioTop + SpectrumHeight + Ui.Unit(17), Ui.Secondary, 11);
            }
            canvas.Restore();
        }
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(item => item?.ToString()).ToHashSet(StringComparer.Ordinal);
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
            var tint = i % 2 == 0 ? Ui.Accent : WorkbenchDesign.Color("secondaryTrack", Ui.Dark);
            var prefix = !isVisible ? "○  " : HasMarkers(track) ? collapsed.Contains(id) ? "›  " : "⌄  " : "";
            Rect(canvas, 0, y, Header, y + rowHeight, id == screen.SelectedTrack ? Ui.Panel : Ui.Inset);
            Rect(canvas, 0, y + rowHeight - 1, Header, y + rowHeight, Ui.Line);
            Text(canvas, prefix + track.Text("name"), Ui.Unit(8), y + Ui.Unit(20), isVisible ? tint : WorkbenchUi.WithOpacity(tint, .45f));
            canvas.Restore();
        }
        Rect(canvas, Header - 1, 0, Header + 1, Height, Ui.Line);
        if (Host.IsPlaying)
        {
            if (follow && !moved && (head < Header || head > Width - Ui.Unit(8)))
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
                return;
            }
            audioBounds.Set(TimeX(graphStart), start, TimeX(graphEnd), start + height);
            paint.Color = Color.White;
            canvas.DrawBitmap(bitmap, null, audioBounds, paint);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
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
        row.SetPadding(Ui.Unit(8), 0, Ui.Unit(5), 0);
        row.SetBackgroundColor(Ui.Inset);
        row.AddView(Ui.Icon("timeline", Ui.Foreground, 19), Ui.Unit(36), -1);
        row.AddView(Ui.Label(Ui.L("时间线"), 14, true), WorkbenchUi.Grow(true));
        row.AddView(Ui.Button("缩小时间线", () => ZoomTo(zoom / 1.4), symbol: "−"));
        scaleLabel = Ui.Label("", 11);
        scaleLabel.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
        scaleLabel.SetTextColor(Ui.Secondary);
        row.AddView(scaleLabel, -2, -1);
        row.AddView(Ui.Button("放大时间线", () => ZoomTo(zoom * 1.4), symbol: "+"));
        UpdateScaleLabel();
        return row;
    }

    private void ZoomTo(double requested, double? anchor = null, float? x = null)
    {
        var focus = x ?? (Header + Width) / 2;
        var time = anchor ?? ProjectTime(focus);
        zoom = Math.Clamp(requested, MINIMUM_SCALE, MAXIMUM_SCALE);
        origin = Math.Clamp(time - (focus - Header) / Scale, 0, MaximumOrigin);
        UpdateScaleLabel();
        RefreshGraph();
        Invalidate();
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
        row.SetBackgroundColor(Ui.Inset);
        void Add(string title, Action action, string symbol, bool selected = false, bool enabled = true)
        {
            var item = Ui.Button(title, action, selected, symbol);
            item.SetMinimumHeight(0);
            item.SetMinimumWidth(0);
            item.SetPadding(0, 0, 0, 0);
            item.TextSize = 15;
            item.Enabled = enabled;
            item.Alpha = enabled ? 1 : .45f;
            item.Selected = selected;
            if (selected)
            {
                item.Background = Ui.Background(WorkbenchUi.WithOpacity(Ui.Accent, .10f), 6);
            }
            row.AddView(item, Ui.Unit(35), Ui.Unit(35));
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
        Add("删除片段", () => screen.EditingShortcut(16), "×", enabled: screen.Selection.Count > 0);
        Toggle("片段边界吸附", "TimelineSnapEnabled", true, "⌁");
        Toggle("按最小刻度步进", "TimelineStepEnabled", false, "┤");
        Add("音频能量边界吸附", () =>
        {
            audioSnap = !audioSnap;
            screen.RequestRender();
        }, "≋", audioSnap, Host.State.Rows("streams").Any() || Host.State.Flag("canAuditionSubtitle"));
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
        }, "✧", koumori, Host.State.Flag("canAuditionSubtitle"));
        Toggle("显示语谱能量图", "TimelineSpectrumVisible", false, "▥");
        Toggle("显示波形", "TimelineWaveformVisible", true, "∿");
        Toggle("选中片段时自动定位", "TimelineAutoSeekEnabled", true, "⌖");
        Add("时间线跟随播放", () =>
        {
            follow = !follow;
            screen.RequestRender();
        }, "◎", follow);
        Add("展开所有轨道动画", () =>
        {
            collapsed.Clear();
            screen.RequestRender();
            Invalidate();
        }, "⌄", enabled: collapsed.Count > 0);
        Add("折叠所有轨道动画", () =>
        {
            collapsed.UnionWith(tracks.Select(track => track.Text("id")));
            screen.RequestRender();
            Invalidate();
        }, "⌃", enabled: tracks.Any(track => !collapsed.Contains(track.Text("id")) && HasMarkers(track)));
        Toggle("经典打轴", "TimelineClassicTimingEnabled", false, "◴");
        Add("事件后续处理器", () => screen.Settings.PostProcess(), "◷", enabled: tracks.Any(track => track.Rows("clips").Any()));
        return vertical ? Ui.Scroll(row) : Ui.Strip(row);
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
            var horizontal = e.GetAxisValue(Axis.Hscroll);
            var vertical = e.GetAxisValue(Axis.Vscroll);
            origin = Math.Clamp(origin - (horizontal != 0 ? horizontal : vertical) * Ui.Unit(80) / Scale, 0, MaximumOrigin);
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
                pressed = Show("TimelineClassicTimingEnabled", false) ? null : Hit(x, y);
                marker = null;
                if (pressed != null)
                {
                    dragBoundaries = Boundaries(pressed.Text("id"));
                    var track = TrackAt(y)!;
                    var bottom = TrackY(Array.IndexOf(tracks, track)) + ClipHeight + MarkerHeight / 2;
                    if (!collapsed.Contains(track.Text("id")) && Math.Abs(y - bottom) < Ui.Unit(7))
                    {
                        marker = pressed.Rows("keyframes").FirstOrDefault(k => Math.Abs(x - TimeX(k["time"].Seconds())) <= Ui.Unit(7));
                    }
                    edge = Math.Abs(TimeX(pressed["start"].Seconds()) - x) < Ui.Unit(8) ? "start" : Math.Abs(TimeX(pressed["end"].Seconds()) - x) < Ui.Unit(8) ? "end" : "move";
                }
                var eventTime = e.DownTime;
                lastDownTime = eventTime;
                PostDelayed(() =>
                {
                    if (lastDownTime != eventTime || hadPinch || moved || !IsAttachedToWindow)
                    {
                        return;
                    }
                    menuOpened = true;
                    Ui.Run(() =>
                    {
                        if (pressed != null)
                        {
                            screen.ClipMenu(pressed);
                        }
                        else if (TrackAt(downY) is { } track)
                        {
                            screen.TrackMenu(track);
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
                if (!hadPinch)
                {
                    pinchWidth = distance;
                    pinchTime = ProjectTime(center);
                    pinchZoom = zoom;
                    hadPinch = true;
                    pressed = null;
                }
                ZoomTo(pinchZoom * distance / pinchWidth, pinchTime, center);
                break;
            case MotionEventActions.Move:
                if (hadPinch || menuOpened)
                {
                    break;
                }
                dragX = x;
                dragY = y;
                moved |= Math.Abs(x - downX) + Math.Abs(y - downY) > Ui.Unit(5);
                if (moved && pressed == null)
                {
                    origin = Math.Clamp(downOrigin - (x - downX) / Scale, 0, MaximumOrigin);
                    verticalOffset = Math.Clamp(downVertical - (y - downY), 0, MaximumVertical);
                    RefreshGraph();
                }
                break;
            case MotionEventActions.Up:
                lastDownTime = -1;
                if (!menuOpened && !hadPinch)
                {
                    Ui.Run(() => Finish(x, y));
                }
                goto case MotionEventActions.Cancel;
            case MotionEventActions.Cancel:
                lastDownTime = -1;
                pressed = null;
                marker = null;
                moved = hadPinch = false;
                Parent?.RequestDisallowInterceptTouchEvent(false);
                break;
        }
        Invalidate();
        return true;
    }

    private long lastDownTime = -1;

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

    private EditingTimestamp? Snap(double time, string? kind = null, bool dragging = false)
    {
        time = Math.Clamp(time, 0, LastTime);
        var tolerance = Math.Min(.25, 10 / zoom);
        EditingTimestamp? nearest = null;
        if (Show("TimelineSnapEnabled", true))
        {
            var points = dragging ? dragBoundaries : clipBoundaries;
            var low = 0;
            var high = points.Length;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (points[middle].Seconds < time)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            foreach (var index in new[] { low - 1, low })
            {
                if (index >= 0 && index < points.Length && Math.Abs(points[index].Seconds - time) <= tolerance
                    && (nearest == null || Math.Abs(points[index].Seconds - time) < Math.Abs(nearest.Value.Seconds - time)))
                {
                    nearest = points[index];
                }
            }
        }
        if (kind != null && Host.Settings.At("Koumori.SnapEnabled")?.GetValue<bool>() == true)
        {
            var times = Host.State["snapBoundaries"]?[kind] as JsonArray ?? [];
            var model = times.Select(value => (double)value!).OrderBy(value => Math.Abs(value - time)).FirstOrDefault(double.NaN);
            var maximum = Math.Min(Host.Settings["Koumori"].Number("MaximumSnapMilliseconds", 250) / 1000, 8 / zoom);
            if (model >= 0 && Math.Abs(model - time) <= maximum
                && (nearest == null || Math.Abs(model - time) < Math.Abs(nearest.Value.Seconds - time)))
            {
                nearest = EditingTimestamp.FromSeconds(model);
            }
        }
        if (nearest != null)
        {
            return nearest;
        }
        if (audioSnap && peaks is { Count: > 2 } && graphEnd > graphStart)
        {
            var best = double.PositiveInfinity;
            for (var i = 1; i < peaks.Count; i++)
            {
                var x = graphStart + (graphEnd - graphStart) * i / peaks.Count;
                if (Math.Abs(time - x) > tolerance)
                {
                    continue;
                }
                double Energy(int n) => Math.Max(peaks[n].Number("max"), -peaks[n].Number("min"));
                var previous = Energy(i - 1);
                var next = Energy(i);
                var distance = Math.Abs(time - x);
                if (distance < best && Math.Abs(next - previous) > 0.05 && (previous < 0.03 || next < 0.03))
                {
                    nearest = EditingTimestamp.FromSeconds(x);
                    best = distance;
                }
            }
        }
        return nearest;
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
        var minimum = Math.Min(.001, length.Seconds);
        var subtitle = pressed["subtitleId"] != null;
        var time = ProjectTime(x);
        if (edge == "start")
        {
            var snap = Snap(time, subtitle ? "start" : null, true);
            var start = snap ?? Stepped(time);
            var largest = originalEnd.Seconds - minimum;
            return start.Seconds <= largest ? (start, originalEnd, false, snap, track)
                : (EditingTimestamp.FromSeconds(largest), originalEnd, false, null, track);
        }
        if (edge == "end")
        {
            var snap = Snap(time, subtitle ? "end" : null, true);
            var end = snap ?? Stepped(time);
            var smallest = originalStart.Seconds + minimum;
            return end.Seconds >= smallest ? (originalStart, end, true, snap, track)
                : (originalStart, EditingTimestamp.FromSeconds(smallest), true, null, track);
        }
        track = TrackAt(y).Text("id", track);
        var position = Math.Max(0, originalStart.Seconds + time - ProjectTime(downX));
        var startTarget = Snap(position, subtitle ? "start" : null, true);
        var endTarget = Snap(position + length.Seconds, subtitle ? "end" : null, true);
        if (endTarget is { } target && (startTarget == null || Math.Abs(target.Seconds - length.Seconds - position)
            < Math.Abs(startTarget.Value.Seconds - position)) && target.CompareTo(length) >= 0)
        {
            return (target - length, target, true, endTarget, track);
        }
        var from = startTarget ?? Stepped(position);
        return (from, from + length, false, startTarget, track);
    }

    private EditingTimestamp MarkerTime(JsonObject clip, float x)
    {
        var start = EditingTimestamp.From(clip["start"]);
        var end = EditingTimestamp.From(clip["end"]);
        var proposed = ProjectTime(x);
        var time = Snap(proposed, dragging: true) ?? Stepped(proposed);
        return time.CompareTo(start) < 0 ? start : time.CompareTo(end) > 0 ? end : time;
    }

    private void Finish(float x, float y)
    {
        if (pressed == null)
        {
            if (moved)
            {
                return;
            }
            if (x < Header && TrackAt(y) is { } track)
            {
                screen.TrackMenu(track);
                return;
            }
            var proposed = ProjectTime(x);
            var classic = Show("TimelineClassicTimingEnabled", false);
            var time = (Snap(proposed, classic ? classicStart == null ? "start" : "end" : null) ?? Stepped(proposed)).Seconds;
            if (Show("TimelineClassicTimingEnabled", false) && y >= Ruler)
            {
                if (classicStart is { } start && time > start)
                {
                    Ui.Command("appendCue", new()
                    {
                        ["trackId"] = screen.SelectedTrack,
                        ["start"] = WorkbenchData.Time(start),
                        ["end"] = WorkbenchData.Time(time),
                        ["text"] = ""
                    });
                    classicStart = null;
                }
                else
                {
                    classicStart = time;
                }
            }
            Host.Seek(time);
            return;
        }
        screen.Select(pressed, !moved && Show("TimelineAutoSeekEnabled", true));
        if (!moved)
        {
            PerformClick();
            return;
        }
        if (marker != null)
        {
            var change = marker.DeepClone().AsObject();
            change["layerId"] = pressed.Text("id");
            change["newTime"] = MarkerTime(pressed, x).Write();
            Ui.Command("sceneMoveKey", change);
            return;
        }
        if (TimingDrag(x, y) is not { } timing || timing.End.CompareTo(timing.Start) <= 0)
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
        Ui.Command("updateLayerTiming", changeTiming);
    }
}
