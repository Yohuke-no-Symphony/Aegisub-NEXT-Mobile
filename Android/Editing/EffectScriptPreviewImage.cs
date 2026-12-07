using Android.Content;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectScriptPreviewImage(Context context) : ImageView(context)
{
    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        var height = Math.Max(1, (int)Math.Round(width * 9 / 16d));
        SetMeasuredDimension(width, height);
    }
}
