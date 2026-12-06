using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneMaskFlow(WorkbenchUi ui, int horizontalSpacing, int verticalSpacing) : ViewGroup(ui.Activity)
{
    private readonly List<(int Left, int Top)> positions = [];

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        var left = 0;
        var top = 0;
        var rowHeight = 0;
        positions.Clear();
        for (var index = 0; index < ChildCount; index++)
        {
            var child = GetChildAt(index)!;
            MeasureChild(child, widthMeasureSpec, heightMeasureSpec);
            if (left > 0 && left + child.MeasuredWidth > width)
            {
                left = 0;
                top += rowHeight + ui.Unit(verticalSpacing);
                rowHeight = 0;
            }
            positions.Add((left, top));
            left += child.MeasuredWidth + ui.Unit(horizontalSpacing);
            rowHeight = Math.Max(rowHeight, child.MeasuredHeight);
        }
        SetMeasuredDimension(width, ResolveSize(top + rowHeight, heightMeasureSpec));
    }

    protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
    {
        for (var index = 0; index < ChildCount; index++)
        {
            var child = GetChildAt(index)!;
            var position = positions[index];
            child.Layout(position.Left, position.Top, position.Left + child.MeasuredWidth, position.Top + child.MeasuredHeight);
        }
    }
}
