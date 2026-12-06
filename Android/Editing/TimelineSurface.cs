using Android.Graphics;
using Android.Views;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TimelineSurface : View
{
    private readonly WorkbenchScreen screen;
    private readonly Paint paint = new(PaintFlags.AntiAlias);
    private JsonObject[] tracks = [];
    private JsonArray? peaks;
    private Bitmap? audioBitmap;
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
    private double zoom = 76;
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
    private float Header => Ui.Unit(80);
    private float Ruler => Ui.Unit(27);
    private float RowHeight => Ui.Unit(43);
    private float AudioHeight => (Show("TimelineWaveformVisible", true) || Show("TimelineSpectrumVisible", true)) && peaks?.Count > 0 ? Ui.Unit(55) : 0;
    private float TrackTop => Ruler + AudioHeight;
    private double Scale => Ui.Unit(100) * zoom / 100;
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
        zoom = 76;
        collapsed.Clear();
        classicStart = null;
    }

    internal void RefreshData()
    {
        tracks = Host.State.Rows("sceneTracks").ToArray();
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
                ["start"] = start - shift,
                ["end"] = end - shift,
                ["width"] = Math.Min(768, Math.Max(1, Width - (int)Header))
            };
            var graph = await Task.Run(() => Host.Query(request));
            if (version != graphVersion || graphDisposed || !IsAttachedToWindow)
            {
                return;
            }
            peaks = graph["peaks"] as JsonArray;
            var next = CreateAudioBitmap(graph);
            audioBitmap?.Dispose();
            audioBitmap = next;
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

    private Bitmap? CreateAudioBitmap(JsonObject graph)
    {
        if (graph["peaks"] is not JsonArray bins || bins.Count == 0)
        {
            return null;
        }
        var width = bins.Count;
        const int height = 96;
        var pixels = new int[width * height];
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
        var showSpectrum = Show("TimelineSpectrumVisible", true);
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
                        pixels[y * width + x] = argb;
                    }
                }
            }
            if (showWave)
            {
                var top = Math.Clamp((int)((1 - bins[x].Number("max") * gain) * (height - 1) / 2), 0, height - 1);
                var bottom = Math.Clamp((int)((1 - bins[x].Number("min") * gain) * (height - 1) / 2), 0, height - 1);
                for (var y = top; y <= bottom; y++)
                {
                    pixels[y * width + x] = waveColor;
                }
            }
        }
        return Bitmap.CreateBitmap(pixels, width, height, Bitmap.Config.Argb8888!);
    }

    private float TimeX(double time) => Header + (float)((time - origin) * Scale);
    private double ProjectTime(float x) => Math.Max(0, origin + (x - Header) / Scale);
    private double LastTime => Math.Max(Host.DurationSeconds, tracks.SelectMany(t => t.Rows("clips")).Select(c => c["end"].Seconds()).DefaultIfEmpty(0).Max()) + 10;
    private float TrackY(int index) => TrackTop + index * RowHeight - verticalOffset;
    private JsonObject? TrackAt(float y)
    {
        var index = (int)Math.Floor((y - TrackTop + verticalOffset) / RowHeight);
        return y < TrackTop || index < 0 || index >= tracks.Length ? null : tracks[index];
    }

    private JsonObject? Hit(float x, float y)
    {
        if (x < Header || TrackAt(y) is not { } track)
        {
            return null;
        }
        return track.Rows("clips").LastOrDefault(clip => x >= TimeX(clip["start"].Seconds()) - Ui.Unit(3) && x <= TimeX(clip["end"].Seconds()) + Ui.Unit(3));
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
        canvas.DrawColor(Ui.Panel);
        canvas.Save();
        canvas.ClipRect(Header, 0, Width, Height);
        var ideal = Ui.Unit(95) / Scale;
        var power = Math.Pow(10, Math.Floor(Math.Log10(ideal)));
        var step = new[] { 1d, 2, 5, 10 }.First(x => x * power >= ideal) * power;
        for (var time = Math.Floor(origin / step) * step; TimeX(time) < Width; time += step)
        {
            var x = TimeX(time);
            Rect(canvas, x, 0, x + 1, Height, Ui.Line);
            Text(canvas, WorkbenchData.Clock(time), x + Ui.Unit(3), Ruler - Ui.Unit(8), Ui.Secondary, 10);
        }
        DrawAudio(canvas);
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var y = TrackY(i);
            if (y + RowHeight <= TrackTop || y > Height)
            {
                continue;
            }
            canvas.Save();
            canvas.ClipRect(Header, Math.Max(y, TrackTop), Width, y + RowHeight);
            Rect(canvas, Header, y, Width, y + 1, Ui.Line);
            foreach (var clip in track.Rows("clips"))
            {
                var left = TimeX(clip["start"].Seconds());
                var right = TimeX(clip["end"].Seconds());
                if (pressed == clip && moved && !hadPinch && marker == null)
                {
                    if (edge != "end")
                    {
                        left += dragX - downX;
                    }
                    if (edge != "start")
                    {
                        right += dragX - downX;
                    }
                }
                if (right < Header || left > Width)
                {
                    continue;
                }
                var selected = screen.Selection.Contains(clip.Text("id"));
                var color = selected ? selectedColor : inactiveColor;
                var top = y + Ui.Unit(6);
                var bottom = y + RowHeight - Ui.Unit(5);
                paint.Color = color;
                canvas.DrawRoundRect(left, top, Math.Max(left + 2, right), bottom, Ui.Unit(4), Ui.Unit(4), paint);
                Rect(canvas, left, top, left + Ui.Unit(1), bottom, startColor);
                Rect(canvas, right - Ui.Unit(1), top, right, bottom, endColor);
                canvas.Save();
                canvas.ClipRect(Math.Max(Header, left), top, right, bottom);
                Text(canvas, clip.Text("name"), Math.Max(Header, left) + Ui.Unit(4), top + Ui.Unit(14), selected ? Color.White : Ui.Foreground);
                if (!collapsed.Contains(track.Text("id")))
                {
                    foreach (var key in clip.Rows("keyframes"))
                    {
                        var x = key == marker && moved ? dragX : TimeX(key["time"].Seconds());
                        paint.Color = Ui.Accent;
                        canvas.DrawCircle(x, bottom - Ui.Unit(5), Ui.Unit(3), paint);
                    }
                }
                canvas.Restore();
            }
            canvas.Restore();
        }
        var head = TimeX(Host.PositionSeconds);
        Rect(canvas, head - 1, 0, head + Ui.Unit(1.5f), Height, Ui.Accent);
        if (hoverX > Header && Hit(hoverX, hoverY) is { } hoverClip)
        {
            var atEdge = Math.Abs(hoverX - TimeX(hoverClip["start"].Seconds())) < Ui.Unit(9) || Math.Abs(hoverX - TimeX(hoverClip["end"].Seconds())) < Ui.Unit(9);
            Text(canvas, atEdge ? "↔" : "✥", hoverX + Ui.Unit(7), hoverY - Ui.Unit(6), Ui.Foreground, 13);
        }
        canvas.Restore();
        Rect(canvas, 0, 0, Header, Height, Ui.Inset);
        Text(canvas, Ui.L("时间线"), Ui.Unit(6), Ruler - Ui.Unit(8), Ui.Secondary);
        if (AudioHeight > 0)
        {
            Text(canvas, Ui.L("音频"), Ui.Unit(6), Ruler + AudioHeight / 2, Ui.Secondary);
        }
        for (var i = 0; i < tracks.Length; i++)
        {
            var y = TrackY(i);
            if (y >= Height || y + RowHeight <= TrackTop)
            {
                continue;
            }
            canvas.Save();
            canvas.ClipRect(0, Math.Max(y, TrackTop), Header, y + RowHeight);
            Rect(canvas, 0, y, Header, y + 1, Ui.Line);
            Text(canvas, tracks[i].Text("name"), Ui.Unit(4), y + RowHeight * 0.58f, tracks[i].Text("id") == screen.SelectedTrack ? Ui.Accent : Ui.Foreground);
            canvas.Restore();
        }
        if (Host.IsPlaying)
        {
            if (Show("TimelineFollow", true) && !moved && (head < Header || head > Width - Ui.Unit(8)))
            {
                origin = Math.Max(0, Host.PositionSeconds - Math.Max(0, (Width - Header) / Scale) * 0.15);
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
        if (AudioHeight == 0 || audioBitmap == null)
        {
            return;
        }
        audioBounds.Set(TimeX(graphStart), Ruler, TimeX(graphEnd), Ruler + AudioHeight);
        paint.Color = Color.White;
        canvas.DrawBitmap(audioBitmap, null, audioBounds, paint);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            graphDisposed = true;
            ++graphVersion;
            audioBitmap?.Dispose();
            paint.Dispose();
            audioBounds.Dispose();
        }
        base.Dispose(disposing);
    }

    internal View Tools()
    {
        var row = Ui.Stack(true);
        void Toggle(string title, string key, bool initial, string symbol)
        {
            row.AddView(Ui.Button(title, () =>
            {
                Host.Perform("setSetting", new()
                {
                    ["key"] = key,
                    ["value"] = !Show(key, initial)
                });
                Invalidate();
            }, Show(key, initial), symbol));
        }
        row.AddView(Ui.Button("轨道", () =>
        {
            var track = tracks.FirstOrDefault(t => t.Text("id") == screen.SelectedTrack) ?? tracks.FirstOrDefault();
            if (track != null)
            {
                screen.TrackMenu(track);
            }
            else
            {
                Ui.Prompt("添加轨道", "", name => Ui.Command("appendTrack", new() { ["name"] = name }));
            }
        }, symbol: "☰"));
        row.AddView(Ui.Button("删除片段", () => screen.EditingShortcut(16), symbol: "×"));
        Toggle("片段边界吸附", "TimelineSnapEnabled", true, "⌁");
        Toggle("按最小刻度步进", "TimelineStepEnabled", false, "┤");
        Toggle("音频能量边界吸附", "TimelineAudioSnapEnabled", false, "≋");
        Toggle("显示语谱能量图", "TimelineSpectrumVisible", true, "▥");
        Toggle("显示波形", "TimelineWaveformVisible", true, "∿");
        Toggle("时间线跟随播放", "TimelineFollow", true, "◎");
        Toggle("选中片段时自动定位", "TimelineAutoSeekEnabled", true, "⌖");
        Toggle("经典打轴", "TimelineClassicTimingEnabled", false, "◴");
        row.AddView(Ui.Button("Koumori 智能吸附", () =>
        {
            var enabled = Host.Settings.At("Koumori.SnapEnabled")?.GetValue<bool>() != true;
            Host.Perform("setSetting", new()
            {
                ["key"] = "Koumori.SnapEnabled",
                ["value"] = enabled
            });
            if (enabled)
            {
                Host.Perform("analyzeTiming");
            }
        }, symbol: "✧"));
        row.AddView(Ui.Button("事件后续处理器", () => screen.Settings.PostProcess(), symbol: "◷"));
        row.AddView(Ui.Button("折叠所有轨道动画", () =>
        {
            if (collapsed.Count == 0)
            {
                collapsed.UnionWith(tracks.Select(t => t.Text("id")));
            }
            else
            {
                collapsed.Clear();
            }
            Invalidate();
        }, symbol: "⌃"));
        return Ui.Strip(row);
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
            origin = Math.Clamp(origin - (horizontal != 0 ? horizontal : vertical) * 80 / Scale, 0, LastTime);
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
                pressed = Hit(x, y);
                marker = null;
                if (pressed != null)
                {
                    var track = TrackAt(y)!;
                    var bottom = TrackY(Array.IndexOf(tracks, track)) + RowHeight - Ui.Unit(10);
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
                var distance = Math.Max(1, Math.Abs(e.GetX(0) - e.GetX(1)));
                if (!hadPinch)
                {
                    pinchWidth = distance;
                    pinchTime = ProjectTime(center);
                    pinchZoom = zoom;
                    hadPinch = true;
                    pressed = null;
                }
                zoom = Math.Clamp(pinchZoom * distance / pinchWidth, 1.5, 3000);
                origin = Math.Max(0, pinchTime - (center - Header) / Scale);
                RefreshGraph();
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
                    origin = Math.Clamp(downOrigin - (x - downX) / Scale, 0, LastTime);
                    verticalOffset = Math.Clamp(downVertical - (y - downY), 0, Math.Max(0, tracks.Length * RowHeight - (Height - TrackTop)));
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

    private double Snap(double time, bool end)
    {
        var tolerance = Ui.Unit(8) / Scale;
        var candidates = new List<double>();
        if (Show("TimelineSnapEnabled", true))
        {
            candidates.Add(Host.PositionSeconds);
            candidates.AddRange(tracks.SelectMany(t => t.Rows("clips")).Where(c => c != pressed).SelectMany(c => new[] { c["start"].Seconds(), c["end"].Seconds() }));
        }
        if (Show("TimelineAudioSnapEnabled", false) && peaks is { Count: > 2 } && graphEnd > graphStart)
        {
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
                if (Math.Abs(next - previous) > 0.05 && (previous < 0.03 || next < 0.03))
                {
                    candidates.Add(x);
                }
            }
        }
        var nearest = candidates.OrderBy(value => Math.Abs(value - time)).FirstOrDefault(double.NaN);
        if (double.IsFinite(nearest) && Math.Abs(nearest - time) <= tolerance)
        {
            time = nearest;
        }
        if (Host.Settings.At("Koumori.Enabled")?.GetValue<bool>() == true && Host.Settings.At("Koumori.SnapEnabled")?.GetValue<bool>() == true)
        {
            var times = Host.State["snapBoundaries"]?[end ? "end" : "start"] as JsonArray ?? [];
            var model = times.Select(n => (double)n!).OrderBy(value => Math.Abs(value - time)).FirstOrDefault(double.NaN);
            var maximum = Host.Settings["Koumori"].Number("MaximumSnapMilliseconds", 250);
            if (double.IsFinite(model) && Math.Abs(model - time) * 1000 <= maximum)
            {
                time = model;
            }
        }
        if (Show("TimelineStepEnabled", false))
        {
            var step = Math.Pow(10, Math.Floor(Math.Log10(Ui.Unit(14) / Scale)));
            time = Math.Round(time / step) * step;
        }
        return Math.Max(0, time);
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
            var time = ProjectTime(x);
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
            change["newTime"] = WorkbenchData.Time(Snap(ProjectTime(x), false));
            Ui.Command("sceneMoveKey", change);
            return;
        }
        var delta = (x - downX) / Scale;
        var previousStart = pressed["start"].Seconds();
        var previousEnd = pressed["end"].Seconds();
        var from = edge == "end" ? previousStart : Snap(previousStart + delta, false);
        var to = edge switch
        {
            "start" => previousEnd,
            "end" => Snap(previousEnd + delta, true),
            _ => from + previousEnd - previousStart
        };
        if (to <= from)
        {
            return;
        }
        Ui.Command("updateLayerTiming", new()
        {
            ["id"] = pressed.Text("id"),
            ["trackId"] = (TrackAt(y) ?? TrackAt(downY)).Text("id", pressed.Text("trackId")),
            ["start"] = WorkbenchData.Time(from),
            ["end"] = WorkbenchData.Time(to),
            ["isEnabled"] = edge == "move"
        });
    }
}
