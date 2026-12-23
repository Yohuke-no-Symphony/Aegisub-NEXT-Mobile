using Android.Graphics;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class TimelineSurface
{
    private (SpeechCandidate Row, double Start, double End, Color Tint, int Lane)[] speechRows = [];
    private float SpeechHeight => speechRows.Length == 0 ? 0 : Ui.Unit(28);

    internal void RefreshSpeech()
    {
        var review = Host.SpeechReview;
        if (!review.ShowOnTimeline || !review.Current("speakers"))
        {
            speechRows = [];
        }
        else
        {
            var lanes = new double[2];
            var limit = Host.DurationSeconds;
            var visible = new List<(SpeechCandidate, double, double, Color, int)>();
            foreach (var row in review.Visible("speakers"))
            {
                try
                {
                    var (start, end) = row.Read(limit);
                    var lane = start.Seconds >= lanes[0] ? 0 : 1;
                    lanes[lane] = end.Seconds;
                    visible.Add((row, start.Seconds, end.Seconds, WorkbenchUi.FromCss(row.Color, "#4568DC"), lane));
                }
                catch (Exception error) when (error is FormatException or InvalidOperationException)
                {
                    // An incomplete timestamp stays in the editor until the user finishes it.
                }
            }
            speechRows = visible.OrderBy(row => row.Item2).ToArray();
        }
        viewportNeedsLayout = true;
        Invalidate();
    }

    internal void FocusSpeech(double start, double end)
    {
        DelayPlaybackFollow();
        if (Width > Header)
        {
            origin = Math.Clamp((start + end) / 2 - (Width - Header) / (2 * Scale), 0, MaximumOrigin);
            RefreshGraph();
        }
        Invalidate();
    }

    private void DrawSpeech(Canvas canvas)
    {
        var top = Ruler - SpeechHeight;
        var half = SpeechHeight / 2;
        foreach (var (row, start, end, color, lane) in speechRows)
        {
            var left = TimeX(start);
            if (left > Width)
            {
                break;
            }
            var right = Math.Max(left + Ui.Unit(2), TimeX(end));
            if (right <= Header)
            {
                continue;
            }
            var y = top + lane * half;
            var selected = row.Id == Host.SpeechReview.Focused;
            var tint = selected ? Ui.Accent : color;
            Rect(canvas, left, y, right, y + half - 1, WorkbenchUi.WithOpacity(tint, selected ? .65f : .32f));
            Rect(canvas, left, y, left + 2, y + half - 1, tint);
            if (right - left > Ui.Unit(24))
            {
                canvas.Save();
                canvas.ClipRect(Math.Max(left, Header), y, right, y + half);
                Text(canvas, row.Name, Math.Max(Header, left) + Ui.Unit(4), y + Ui.Unit(11), Ui.Foreground, 10);
                canvas.Restore();
            }
        }
    }

    private bool TryReviewSpeech(float x, float y)
    {
        if (x < Header || y < Ruler - SpeechHeight || y >= Ruler)
        {
            return false;
        }
        var lane = y >= Ruler - SpeechHeight / 2 ? 1 : 0;
        foreach (var (row, start, end, _, target) in speechRows)
        {
            if (lane == target && x >= TimeX(start) && x <= Math.Max(TimeX(end), TimeX(start) + Ui.Unit(2)))
            {
                Host.SpeechReview.Mode = "speakers";
                Host.SpeechReview.Focused = row.Id;
                Host.Seek(start);
                screen.ShowSpeech();
                return true;
            }
        }
        return false;
    }
}
