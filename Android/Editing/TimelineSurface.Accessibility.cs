using Android.Graphics;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class TimelineSurface
{
    private readonly TimelineAccessibility accessibility;

    protected override bool DispatchHoverEvent(MotionEvent? e) => e is not null && accessibility.DispatchHoverEvent(e) || base.DispatchHoverEvent(e);

    internal IEnumerable<TimelineAccessibilityItem> AccessibilityItems()
    {
        if (Width <= Header || Height <= 0)
        {
            yield break;
        }
        yield return new("ruler", $"{Ui.L("时间标尺")}，{WorkbenchData.Clock(Host.PositionSeconds)}",
            new Rect((int)Header, 0, Width, (int)Ruler), Adjust: direction =>
            {
                DelayPlaybackFollow();
                var rate = Host.State.Number("mediaFrameRate", 0);
                var step = Show("TimelineStepEnabled", false) ? RulerInterval / 5 : 1 / Math.Max(1, rate > 0 ? rate : 30);
                Host.Seek(Stepped(Host.PositionSeconds + direction * step).Seconds);
                Invalidate();
            });

        foreach (var kind in audioTrackOrder)
        {
            var (rowTop, rowBottom) = AudioTrackBand(kind);
            var top = Math.Max(rowTop, Ruler);
            var bottom = Math.Min(rowBottom, Height);
            if (bottom <= top)
            {
                continue;
            }
            var id = kind == AudioTrackKind.WAVEFORM ? "waveform" : "spectrogram";
            var label = $"{Ui.L(AudioTrackHeightPreferences.HeightLabel(kind))} {AudioTrackHeight(kind)} dp";
            yield return new("audio:" + id, label, new Rect(0, (int)top, (int)Header, (int)Math.Ceiling(bottom)),
                Adjust: direction => screen.AudioTrackHeights.Set(kind, AudioTrackHeight(kind) + direction * AUDIO_TRACK_ACCESSIBILITY_STEP),
                ResourceName: "timeline_audio_" + id);
        }
        var enabled = Host.State.At("visibleTrackIds") as System.Text.Json.Nodes.JsonArray;
        for (var index = 0; index < tracks.Length; index++)
        {
            var track = tracks[index];
            var id = track.Text("id");
            var y = TrackY(index);
            var top = Math.Max(y, Ruler);
            var bottom = Math.Min(Height, y + ClipHeight);
            if (top >= bottom)
            {
                continue;
            }
            var label = track.Text("name");
            if (enabled is not null && !enabled.Any(item => item?.ToString() == id))
            {
                label += "，" + Ui.L("轨道已禁用");
            }
            yield return new("track:" + id, label, new Rect(0, (int)top, (int)Header, (int)Math.Ceiling(bottom)),
                screen.SelectedTrack == id, () =>
                {
                    screen.SelectedTrack = id;
                    screen.SelectedCue = null;
                    screen.SelectedLayer = null;
                    screen.Selection.Clear();
                    screen.RequestRender();
                }, () => Ui.Menu(this, screen.TrackMenu(track), (Header / 2, (top + bottom) / 2)));

            foreach (var clip in track.Rows("clips"))
            {
                var clipId = clip.Text("id");
                var start = clip["start"].Seconds();
                var end = clip["end"].Seconds();
                var x = TimeX(start);
                var left = Math.Max(Header, x);
                var right = Math.Min(Width, Math.Max(x + Ui.Unit(5), TimeX(end)));
                if (left >= right)
                {
                    continue;
                }
                var title = subtitleTitles.GetValueOrDefault(clip.Text("subtitleId")) ?? clip.Text("name");
                var time = $"{WorkbenchData.Clock(start)} {Ui.L("至")} {WorkbenchData.Clock(end)}";
                yield return new("clip:" + clipId, $"{title}，{time}", new Rect((int)left, (int)top, (int)Math.Ceiling(right), (int)Math.Ceiling(bottom)),
                    screen.SelectedLayer == clipId || screen.Selection.Contains(clipId),
                    () => screen.Select(clip, Show("TimelineAutoSeekEnabled", true)), () => Ui.Menu(this, screen.ClipMenu(clip), ((left + right) / 2, (top + bottom) / 2)));
            }
        }
    }
}
