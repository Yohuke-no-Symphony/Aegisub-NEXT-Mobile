using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchAdaptiveActions : LinearLayout
{
    private readonly View first;
    private readonly View last;
    private readonly View spacer;
    private readonly int gap;

    internal WorkbenchAdaptiveActions(WorkbenchUi ui, View first, View last) : base(ui.Activity)
    {
        this.first = first;
        this.last = last;
        gap = ui.Unit(4);
        SetBackgroundColor(ui.Inset);
        SetPadding(ui.Unit(12), ui.Unit(6), ui.Unit(12), ui.Unit(6));
        spacer = new View(ui.Activity);
        AddView(first, -2, -2);
        AddView(spacer, new LayoutParams(0, 1, 1));
        AddView(last, -2, -2);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        first.Measure(0, 0);
        last.Measure(0, 0);
        var available = MeasureSpec.GetSize(widthMeasureSpec) - PaddingLeft - PaddingRight;
        var vertical = available > 0 && first.MeasuredWidth + last.MeasuredWidth + gap > available;
        Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        spacer.Visibility = vertical ? ViewStates.Gone : ViewStates.Visible;
        ((LayoutParams)last.LayoutParameters!).TopMargin = vertical ? gap : 0;
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }
}
