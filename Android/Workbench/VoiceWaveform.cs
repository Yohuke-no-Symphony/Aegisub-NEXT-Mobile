using Android.Graphics;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class VoiceWaveform(WorkbenchUi ui, float[] peaks) : View(ui.Activity)
{
    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        using var paint = new Paint { Color = ui.Accent };
        var step = Width / (float)Math.Max(peaks.Length, 1);
        for (var i = 0; i < peaks.Length; i++)
        {
            var height = Math.Max(1, Height * peaks[i]);
            canvas.DrawRect(step * i, (Height - height) / 2, step * i + Math.Max(1, step - 1), (Height + height) / 2, paint);
        }
    }
}
