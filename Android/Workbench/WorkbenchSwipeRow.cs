using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchSwipeRow : FrameLayout
{
    private readonly View foreground;
    private readonly View trailing;
    private readonly int actionWidth;
    private readonly int touchSlop;
    private float downX;
    private float downY;
    private float downTranslation;
    private bool tracking;
    private bool open;

    internal WorkbenchSwipeRow(WorkbenchUi ui, View foreground, View trailing)
        : base(ui.Activity)
    {
        this.foreground = foreground;
        this.trailing = trailing;
        actionWidth = ui.Unit(124);
        touchSlop = ViewConfiguration.Get(ui.Activity)!.ScaledTouchSlop;
        SetMinimumHeight(Math.Max(foreground.MinimumHeight, ui.Unit(44)));
        trailing.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        AddView(trailing, new FrameLayout.LayoutParams(actionWidth, -1, GravityFlags.End));
        AddView(foreground, -1, -1);
        foreground.LongClick += (_, e) =>
        {
            e.Handled = true;
            SetOpen(true);
        };
    }

    public override bool OnInterceptTouchEvent(MotionEvent? motion)
    {
        if (motion is null)
        {
            return false;
        }
        switch (motion.ActionMasked)
        {
            case MotionEventActions.Down:
                downX = motion.GetX();
                downY = motion.GetY();
                downTranslation = open ? -actionWidth : 0;
                tracking = false;
                return false;
            case MotionEventActions.Move:
                var delta = motion.GetX() - downX;
                if (Math.Abs(delta) > touchSlop && Math.Abs(delta) > Math.Abs(motion.GetY() - downY) &&
                    (delta < 0 || open))
                {
                    tracking = true;
                    foreground.Animate()?.Cancel();
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    return true;
                }
                break;
        }
        return base.OnInterceptTouchEvent(motion);
    }

    public override bool OnTouchEvent(MotionEvent? motion)
    {
        if (!tracking || motion is null)
        {
            return base.OnTouchEvent(motion);
        }
        switch (motion.ActionMasked)
        {
            case MotionEventActions.Move:
                foreground.TranslationX = Math.Clamp(downTranslation + motion.GetX() - downX, -actionWidth, 0);
                break;
            case MotionEventActions.Up:
                tracking = false;
                SetOpen(downTranslation + motion.GetX() - downX <= -actionWidth / 3f);
                break;
            case MotionEventActions.Cancel:
                tracking = false;
                SetOpen(open);
                break;
        }
        return true;
    }

    internal void SetOpen(bool value)
    {
        open = value;
        trailing.ImportantForAccessibility = open ? ImportantForAccessibility.Yes : ImportantForAccessibility.NoHideDescendants;
        foreground.Animate()?.TranslationX(open ? -actionWidth : 0)?.SetDuration(140)?.Start();
    }
}
