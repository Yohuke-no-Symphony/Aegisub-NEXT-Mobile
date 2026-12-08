using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal static class ToolbarToolTip
{
    internal static T Attach<T>(WorkbenchUi ui, T button, string? title = null) where T : View
    {
        var label = title == null ? button.ContentDescription : ui.L(title);
        button.TooltipText = null;
        TextView? bubble = null;
        ViewGroupOverlay? overlay = null;

        button.Touch += (_, args) =>
        {
            args.Handled = false;
            if (args.Event is not { } motion)
            {
                return;
            }
            switch (motion.ActionMasked)
            {
                case MotionEventActions.Down:
                    Show();
                    break;
                case MotionEventActions.Move when motion.GetX() < 0 || motion.GetX() >= button.Width ||
                                                  motion.GetY() < 0 || motion.GetY() >= button.Height:
                case MotionEventActions.PointerDown:
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                case MotionEventActions.Outside:
                    Hide();
                    break;
            }
        };
        button.Hover += (_, args) =>
        {
            args.Handled = false;
            switch (args.Event?.ActionMasked)
            {
                case MotionEventActions.HoverEnter:
                    Show();
                    break;
                case MotionEventActions.HoverExit:
                    Hide();
                    break;
            }
        };
        button.ViewDetachedFromWindow += (_, _) => Hide();
        return button;

        void Show()
        {
            if (bubble != null || !button.Enabled || !button.IsShown || string.IsNullOrEmpty(label) ||
                button.RootView is not ViewGroup root || root.Overlay is not ViewGroupOverlay layer)
            {
                return;
            }
            using var anchor = new Rect();
            if (!button.GetGlobalVisibleRect(anchor))
            {
                return;
            }
            using var visible = new Rect();
            root.GetWindowVisibleDisplayFrame(visible);
            var origin = new int[2];
            root.GetLocationOnScreen(origin);
            var left = Math.Max(0, visible.Left - origin[0]);
            var right = Math.Min(root.Width, visible.Right - origin[0]);
            if (right <= left)
            {
                return;
            }

            bubble = ui.Label(label, 12);
            bubble.SetPadding(ui.Unit(8), ui.Unit(5), ui.Unit(8), ui.Unit(5));
            bubble.Background = ui.Background(ui.Panel, 6, border: true);
            bubble.Elevation = ui.Unit(3);
            bubble.ImportantForAccessibility = ImportantForAccessibility.No;
            bubble.Measure(View.MeasureSpec.MakeMeasureSpec(right - left, MeasureSpecMode.AtMost),
                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            var width = bubble.MeasuredWidth;
            var height = bubble.MeasuredHeight;
            var x = Math.Clamp(anchor.CenterX() - width / 2, left, right - width);
            var y = Math.Max(visible.Top - origin[1], anchor.Top - height - ui.Unit(WorkbenchDesign.Metric("toolbarToolTipGap")));
            overlay = layer;
            overlay.Add(bubble);
            bubble.Layout(x, y, x + width, y + height);
        }

        void Hide()
        {
            if (bubble != null)
            {
                overlay?.Remove(bubble);
                bubble.Dispose();
                bubble = null;
                overlay = null;
            }
        }
    }
}
