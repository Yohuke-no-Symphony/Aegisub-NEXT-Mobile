using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchPopup(WorkbenchUi ui, View anchor, View body, (float X, float Y)? point = null)
{
    private readonly PopupWindow popup = new(body, 1, 1, true)
    {
        OutsideTouchable = true,
        IsLaidOutInScreen = true,
        Elevation = ui.Unit(12),
        InputMethodMode = Android.Widget.InputMethod.NotNeeded
    };
    private int width;
    private int height;
    private WorkbenchMenuBounds? current;

    internal void Show(int desiredWidth, int desiredHeight, Action closed, bool editable = false)
    {
        var observer = anchor.ViewTreeObserver!;
        popup.SetBackgroundDrawable(ui.Background(ui.Panel, 14, true));
        if (editable)
        {
            popup.InputMethodMode = Android.Widget.InputMethod.Needed;
            popup.SoftInputMode = SoftInput.AdjustResize;
        }
        popup.DismissEvent += (_, _) =>
        {
            if (observer.IsAlive)
            {
                observer.GlobalLayout -= Reposition;
            }
            anchor.ViewDetachedFromWindow -= Detached;
            closed();
        };
        Resize(desiredWidth, desiredHeight);
        observer.GlobalLayout += Reposition;
        anchor.ViewDetachedFromWindow += Detached;
    }

    internal void Dismiss() => popup.Dismiss();

    internal void Resize(int desiredWidth, int desiredHeight)
    {
        width = desiredWidth;
        height = desiredHeight;
        Reposition(null, EventArgs.Empty);
    }

    private void Detached(object? sender, View.ViewDetachedFromWindowEventArgs e) => Dismiss();

    private void Reposition(object? sender, EventArgs args)
    {
        if (!anchor.IsAttachedToWindow)
        {
            Dismiss();
            return;
        }
        var location = new int[2];
        using var frame = new Android.Graphics.Rect();
        anchor.GetWindowVisibleDisplayFrame(frame);
        var decor = ui.Activity.Window!.DecorView;
        var insets = decor.RootWindowInsets?.GetInsets(
            WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime());
        if (insets != null)
        {
            decor.GetLocationOnScreen(location);
            frame.Intersect(location[0] + insets.Left, location[1] + insets.Top,
                location[0] + decor.Width - insets.Right, location[1] + decor.Height - insets.Bottom);
        }
        var margin = ui.Unit(8);
        var visible = new WorkbenchMenuBounds(frame.Left + margin, frame.Top + margin,
            Math.Max(1, frame.Width() - 2 * margin), Math.Max(1, frame.Height() - 2 * margin));
        anchor.GetLocationOnScreen(location);
        var center = location[0] + (int)(point?.X ?? anchor.Width / 2f);
        var top = location[1] + (int)(point?.Y ?? 0);
        var bottom = location[1] + (int)(point?.Y ?? anchor.Height);
        var bounds = visible.Place(center, top, bottom, width, height, ui.Unit(5));
        if (current == bounds)
        {
            return;
        }
        current = bounds;
        if (popup.IsShowing)
        {
            popup.Update(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        else
        {
            popup.Width = bounds.Width;
            popup.Height = bounds.Height;
            popup.ShowAtLocation(anchor, GravityFlags.Top | GravityFlags.Left, bounds.X, bounds.Y);
        }
    }
}
