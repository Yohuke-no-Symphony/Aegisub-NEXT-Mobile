using System.Globalization;
using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class KaraokeTimingAxis : ViewGroup
{
    private const int RULER_HEIGHT = 26;
    private const int HOLD_MILLISECONDS = 400;
    private readonly WorkbenchUi ui;
    private readonly KaraokeTimingEditor editor;
    private readonly KaraokeTimingWord[] words;
    private readonly EditingTimestamp offset;
    private readonly EditingTimestamp duration;
    private readonly JsonObject baseline;
    private readonly TextView[] tiles;
    private readonly Paint paint = new(PaintFlags.AntiAlias);
    private readonly float density;
    private readonly int visibleLanes;
    private KaraokeAxisLayout? frozen;
    private KaraokeEdgeDrag? drag;
    private EditingTimestamp delta = EditingTimestamp.Zero;
    private (KaraokeTimingWord Word, bool Start)? hit;
    private int touchVersion;
    private bool panning;
    private bool pinching;
    private bool active;
    private float downX;
    private float downY;
    private float holdX;
    private float latestX;
    private float pinchDistance;
    private double pinchAnchor;
    private double pinchZoom;
    private double downScroll;
    private float downVertical;
    private float scrollY;

    internal KaraokeTimingAxis(WorkbenchUi ui, KaraokeTimingEditor editor, JsonObject cue, bool expanded)
        : base(ui.Activity)
    {
        this.ui = ui;
        this.editor = editor;
        baseline = cue;
        words = cue.Rows("karaoke").Select(KaraokeTimingWord.Read).ToArray();
        offset = EditingTimestamp.From(cue["animationOffset"]);
        duration = EditingTimestamp.From(cue["end"]) - EditingTimestamp.From(cue["start"]);
        density = ui.Activity.Resources!.DisplayMetrics!.Density;
        visibleLanes = expanded ? 6 : 4;
        Id = Resource.Id.subtitles_karaoke_axis;
        ImportantForAccessibility = ImportantForAccessibility.Yes;
        ContentDescription = ui.L("卡拉 OK");
        SetClipChildren(true);
        SetWillNotDraw(false);
        Background = ui.Background(ui.Inset, false);
        tiles = words.Select(CreateTile).ToArray();
        UpdateSelection();
        RevealPrimary();
    }

    private TextView CreateTile(KaraokeTimingWord word)
    {
        var title = word.Text(editor.Draft);
        if (string.IsNullOrWhiteSpace(title))
        {
            title = ui.L("空白");
        }
        var tile = ui.Label(title, 12, true);
        tile.Id = Resource.Id.subtitles_karaoke_clip;
        tile.Gravity = GravityFlags.Center;
        tile.SetSingleLine(true);
        tile.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        tile.SetPadding(ui.Unit(2), 0, ui.Unit(2), 0);
        tile.ContentDescription = title + ", " + (word.Start - offset).Display() + " – " + (word.End - offset).Display();
        tile.Focusable = true;
        tile.Click += (_, _) => ui.Run(() => Select(word, true));
        AddView(tile, new LayoutParams(-2, -2));
        return tile;
    }

    internal View? SelectedTile(string id)
    {
        var index = Array.FindIndex(words, word => word.Id == id);
        return index >= 0 && tiles[index].IsShown ? tiles[index] : null;
    }

    internal void UpdateSelection()
    {
        for (var index = 0; index < words.Length; index++)
        {
            var word = words[index];
            var selected = editor.Selection.Contains(word.Id);
            var color = selected ? ui.Accent : WorkbenchUi.FromCss(word.ColorHex, "#6D7F90");
            var shape = new Android.Graphics.Drawables.GradientDrawable();
            shape.SetCornerRadius(ui.Unit(4));
            shape.SetColor(WithAlpha(color, selected ? 0.28 : 0.16));
            shape.SetStroke(ui.Unit(editor.Primary == word.Id ? 2 : 1), color);
            var tile = tiles[index];
            tile.Selected = selected;
            tile.Background = shape;
        }
        Invalidate();
    }

    private void Select(KaraokeTimingWord? word, bool tap)
    {
        editor.Select(word, tap);
        if (tap)
        {
            RevealPrimary();
        }
        UpdateSelection();
    }

    internal void RevealPrimary()
    {
        if (editor.Primary is not { } primary || words.FirstOrDefault(word => word.Id == primary) is not { } word)
        {
            return;
        }
        var layout = LayoutFor(Width);
        var lane = layout.Lanes[primary];
        scrollY = Math.Clamp((lane - (visibleLanes - 1) / 2f) * KaraokeAxisLayout.LANE_HEIGHT, 0, MaximumVertical(layout));
        if (Width > 0)
        {
            var box = layout.Box(word);
            var shift = box.Left < 0 ? box.Left - KaraokeAxisLayout.PADDING : box.Right > layout.Width
                ? box.Right - layout.Width + KaraokeAxisLayout.PADDING : 0;
            editor.Scroll = Math.Clamp(editor.Scroll + shift / layout.Scale, 0, layout.Extent);
        }
        RequestLayout();
    }

    private static Color WithAlpha(Color color, double opacity) => new(color.R, color.G, color.B, (byte)(opacity * 255));
    private KaraokeAxisLayout LayoutFor(int width) => frozen ?? new(width / density, words, offset.Seconds, duration.Seconds, editor.Zoom, editor.Scroll);
    private float MaximumVertical(KaraokeAxisLayout layout) => Math.Max(0, layout.LaneCount - visibleLanes) * KaraokeAxisLayout.LANE_HEIGHT;

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        var layout = LayoutFor(width);
        var height = RULER_HEIGHT + Math.Min(visibleLanes, layout.LaneCount) * KaraokeAxisLayout.LANE_HEIGHT;
        if (editor.ShowDurations || drag != null)
        {
            height += 20;
        }
        for (var index = 0; index < words.Length; index++)
        {
            var box = Bounds(layout, words[index]);
            tiles[index].Measure(MeasureSpec.MakeMeasureSpec(box.Right - box.Left, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(box.Bottom - box.Top, MeasureSpecMode.Exactly));
        }
        SetMeasuredDimension(width, ResolveSize(ui.Unit(height), heightMeasureSpec));
    }

    protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
    {
        var layout = LayoutFor(right - left);
        for (var index = 0; index < words.Length; index++)
        {
            var box = Bounds(layout, words[index]);
            var tile = tiles[index];
            tile.Visibility = box.Right > box.Left && box.Bottom > box.Top ? ViewStates.Visible : ViewStates.Invisible;
            tile.Layout(box.Left, box.Top, box.Right, box.Bottom);
        }
    }

    private (int Left, int Right, int Top, int Bottom) Bounds(KaraokeAxisLayout layout, KaraokeTimingWord word)
    {
        var (start, end) = drag?.Adjustment(word, delta) ?? (0, 0);
        var box = layout.Box(word, start, end);
        var lanes = Math.Min(layout.LaneCount, visibleLanes) * KaraokeAxisLayout.LANE_HEIGHT;
        return (ui.Unit(Math.Clamp(box.Left, 0, (float)layout.Width)), ui.Unit(Math.Clamp(box.Right, 0, (float)layout.Width)),
            ui.Unit(RULER_HEIGHT + Math.Clamp(box.Top - scrollY, 0, lanes)), ui.Unit(RULER_HEIGHT + Math.Clamp(box.Bottom - scrollY, 0, lanes)));
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var layout = LayoutFor(Width);
        var lanes = Math.Min(layout.LaneCount, visibleLanes) * KaraokeAxisLayout.LANE_HEIGHT;
        canvas.Save();
        canvas.Scale(density, density);
        canvas.Save();
        canvas.ClipRect(0, RULER_HEIGHT, (float)layout.Width, RULER_HEIGHT + lanes);
        paint.Color = WithAlpha(ui.Line, .15);
        for (var lane = 1; lane < layout.LaneCount; lane += 2)
        {
            var top = RULER_HEIGHT + lane * KaraokeAxisLayout.LANE_HEIGHT - scrollY;
            canvas.DrawRect(0, top, (float)layout.Width, top + KaraokeAxisLayout.LANE_HEIGHT, paint);
        }
        paint.Color = WithAlpha(ui.Secondary, .6);
        foreach (var time in new[] { offset.Seconds, offset.Seconds + duration.Seconds })
        {
            var x = layout.X(time);
            for (var y = RULER_HEIGHT; y < RULER_HEIGHT + lanes; y += 6)
            {
                canvas.DrawLine(x, y, x, y + 3, paint);
            }
        }
        canvas.Restore();
        var ideal = 64 / layout.Scale;
        var power = Math.Pow(10, Math.Floor(Math.Log10(ideal)));
        var interval = new[] { 1d, 2, 5, 10 }.First(value => value * power >= ideal) * power;
        var first = Math.Ceiling((layout.Origin - KaraokeAxisLayout.PADDING / layout.Scale - offset.Seconds) / interval) * interval;
        paint.Color = ui.Secondary;
        paint.TextSize = 11;
        paint.SetTypeface(Typeface.Monospace);
        for (var index = 0; index < layout.Width / 64 + 2; index++)
        {
            var time = first + index * interval;
            var x = layout.X(time + offset.Seconds);
            canvas.DrawLine(x, RULER_HEIGHT - 5, x, RULER_HEIGHT, paint);
            canvas.DrawText(time.ToString("0.####", CultureInfo.CurrentCulture) + " s", x + 3, 13, paint);
        }
        paint.Color = ui.Line;
        canvas.DrawLine(0, RULER_HEIGHT, (float)layout.Width, RULER_HEIGHT, paint);
        if (editor.ShowDurations || drag != null)
        {
            DrawDurations(canvas, layout, RULER_HEIGHT + lanes + 14);
        }
        canvas.Restore();
    }

    private void DrawDurations(Canvas canvas, KaraokeAxisLayout layout, float y)
    {
        paint.Color = ui.Secondary;
        var right = 0f;
        foreach (var word in words.OrderBy(word => word.Start))
        {
            var (start, end) = drag?.Adjustment(word, delta) ?? (0, 0);
            var box = layout.Box(word, start, end);
            if (box.Right < 0 || box.Left > layout.Width)
            {
                continue;
            }
            var durationText = (word.End.Seconds - word.Start.Seconds + end - start).ToString("0.###", CultureInfo.CurrentCulture) + " s";
            var x = Math.Max(right, Math.Max(0, box.Left));
            var width = paint.MeasureText(durationText);
            if (x + width <= layout.Width)
            {
                canvas.DrawText(durationText, x, y, paint);
                right = x + width + 4;
            }
        }
    }

    protected override void DispatchDraw(Canvas canvas)
    {
        base.DispatchDraw(canvas);
        if (editor.MultiSelect || words.FirstOrDefault(word => word.Id == editor.Primary) is not { } primary)
        {
            return;
        }
        var layout = LayoutFor(Width);
        var (start, end) = drag?.Adjustment(primary, delta) ?? (0, 0);
        var box = layout.Box(primary, start, end);
        var y = (box.Top + box.Bottom) / 2 + RULER_HEIGHT - scrollY;
        canvas.Save();
        canvas.Scale(density, density);
        canvas.ClipRect(0, RULER_HEIGHT, (float)layout.Width,
            RULER_HEIGHT + Math.Min(layout.LaneCount, visibleLanes) * KaraokeAxisLayout.LANE_HEIGHT);
        paint.Color = ui.Accent;
        canvas.DrawRoundRect(box.Left - 1.5f, y - 13, box.Left + 1.5f, y + 13, 1.5f, 1.5f, paint);
        canvas.DrawRoundRect(box.Right - 1.5f, y - 13, box.Right + 1.5f, y + 13, 1.5f, 1.5f, paint);
        canvas.Restore();
    }

    public override bool OnInterceptTouchEvent(MotionEvent? ev) => true;

    public override bool OnTouchEvent(MotionEvent? ev)
    {
        if (ev == null)
        {
            return false;
        }
        var x = ev.GetX() / density;
        var y = ev.GetY() / density;
        latestX = x;
        switch (ev.ActionMasked)
        {
            case MotionEventActions.Down:
                Begin(x, y);
                return true;
            case MotionEventActions.PointerDown when ev.PointerCount >= 2:
                Pinch(ev, true);
                return true;
            case MotionEventActions.Move when ev.PointerCount >= 2:
                Pinch(ev, !pinching);
                return true;
            case MotionEventActions.Move:
                Move(x, y);
                return true;
            case MotionEventActions.Up:
                End(x);
                return true;
            case MotionEventActions.Cancel:
                ClearGesture();
                return true;
            default:
                return true;
        }
    }

    private void Begin(float x, float y)
    {
        ClearGesture();
        active = true;
        Parent?.RequestDisallowInterceptTouchEvent(true);
        downX = x;
        downY = y;
        downScroll = editor.Scroll;
        downVertical = scrollY;
        var layout = LayoutFor(Width);
        var lanePosition = y - RULER_HEIGHT + scrollY;
        foreach (var word in words.OrderByDescending(word => word.Id == editor.Primary))
        {
            var box = layout.Box(word);
            if (y >= RULER_HEIGHT && x >= box.Left && x < box.Right && lanePosition >= box.Top && lanePosition < box.Bottom)
            {
                hit = (word, x < (box.Left + box.Right) / 2);
                break;
            }
        }
        if (hit is { } target && !editor.MultiSelect)
        {
            var version = touchVersion;
            PostDelayed(() =>
            {
                if (active && version == touchVersion && IsAttachedToWindow && !panning && !pinching)
                {
                    ui.Run(() =>
                    {
                        if (editor.Draft != editor.CurrentCue.Text("text"))
                        {
                            Select(target.Word, false);
                            return;
                        }
                        Select(target.Word, false);
                        holdX = latestX;
                        frozen = layout;
                        drag = new(target.Word, words, target.Start, editor.Linked, editor.Snap, layout.Scale, offset, duration);
                        PerformHapticFeedback(FeedbackConstants.LongPress);
                    });
                }
            }, HOLD_MILLISECONDS);
        }
    }

    private void Move(float x, float y)
    {
        if (!active || pinching)
        {
            return;
        }
        if (drag != null)
        {
            ui.Run(() =>
            {
                delta = drag.Delta(Math.Abs(x - holdX) >= 2 ? x - holdX : 0);
                RequestLayout();
                Invalidate();
            });
            return;
        }
        var horizontal = x - downX;
        var vertical = y - downY;
        if (!panning && horizontal * horizontal + vertical * vertical > 7 * 7)
        {
            panning = true;
            ++touchVersion;
        }
        if (panning)
        {
            var layout = LayoutFor(Width);
            if (Math.Abs(vertical) > Math.Abs(horizontal))
            {
                var maximum = MaximumVertical(layout);
                scrollY = Math.Clamp(downVertical - vertical, 0, maximum);
                if (maximum == 0)
                {
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                }
            }
            else
            {
                editor.Scroll = Math.Clamp(downScroll - horizontal / layout.Scale, 0, layout.Extent);
            }
            RequestLayout();
            Invalidate();
        }
    }

    private void Pinch(MotionEvent ev, bool begin)
    {
        var horizontal = (ev.GetX(1) - ev.GetX(0)) / density;
        var vertical = (ev.GetY(1) - ev.GetY(0)) / density;
        var distance = Math.Max(1, (float)Math.Sqrt(horizontal * horizontal + vertical * vertical));
        var center = (ev.GetX(0) + ev.GetX(1)) / density / 2;
        if (begin)
        {
            drag = null;
            frozen = null;
            pinching = true;
            ++touchVersion;
            var original = LayoutFor(Width);
            pinchDistance = distance;
            pinchZoom = editor.Zoom;
            pinchAnchor = original.Origin + (center - KaraokeAxisLayout.PADDING) / original.Scale;
        }
        var layout = LayoutFor(Width);
        var usable = Math.Max(1, layout.Width - KaraokeAxisLayout.PADDING * 2);
        editor.Zoom = Math.Clamp(pinchZoom * distance / pinchDistance, .25, Math.Max(1, 48_000 * layout.Extent / usable));
        var scale = usable * editor.Zoom / layout.Extent;
        editor.Scroll = Math.Clamp(pinchAnchor - layout.Minimum - (center - KaraokeAxisLayout.PADDING) / scale, 0, layout.Extent);
        RequestLayout();
        Invalidate();
    }

    private void End(float x)
    {
        if (drag != null)
        {
            ui.Run(() =>
            {
                var change = drag.Command(drag.Delta(Math.Abs(x - holdX) >= 2 ? x - holdX : 0));
                if (change != null && JsonNode.DeepEquals(baseline, editor.CurrentCue))
                {
                    editor.CommitDrag(change);
                }
            });
        }
        else if (active && !pinching && !panning)
        {
            ui.Run(() => Select(hit?.Word, true));
        }
        ClearGesture();
    }

    private void ClearGesture()
    {
        ++touchVersion;
        active = panning = pinching = false;
        drag = null;
        frozen = null;
        hit = null;
        delta = EditingTimestamp.Zero;
        Parent?.RequestDisallowInterceptTouchEvent(false);
        RequestLayout();
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        ++touchVersion;
        active = false;
        base.OnDetachedFromWindow();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            paint.Dispose();
        }
        base.Dispose(disposing);
    }
}
