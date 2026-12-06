using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class AdaptiveCards(WorkbenchUi ui, int minimumWidth, int height) : ViewGroup(ui.Activity)
{
    private int columns = 1;
    private int tileWidth;
    private readonly int gap = ui.Unit(7);
    private readonly int minimum = ui.Unit(minimumWidth);
    private readonly int tileHeight = ui.Unit(height);

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        columns = Math.Max(1, (width + gap) / (minimum + gap));
        tileWidth = Math.Max(0, (width - (columns - 1) * gap) / columns);
        for (var index = 0; index < ChildCount; index++)
        {
            GetChildAt(index)!.Measure(MeasureSpec.MakeMeasureSpec(tileWidth, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(tileHeight, MeasureSpecMode.Exactly));
        }
        var rows = (ChildCount + columns - 1) / columns;
        SetMeasuredDimension(width, rows == 0 ? 0 : rows * (tileHeight + gap) - gap);
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        for (var index = 0; index < ChildCount; index++)
        {
            var x = index % columns * (tileWidth + gap);
            var y = index / columns * (tileHeight + gap);
            GetChildAt(index)!.Layout(x, y, x + tileWidth, y + tileHeight);
        }
    }
}
