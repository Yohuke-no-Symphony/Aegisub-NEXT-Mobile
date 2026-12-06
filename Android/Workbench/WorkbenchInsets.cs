using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchInsets(Action onChanged, Action<int> onKeyboardInset) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
{
    private (int Left, int Top, int Right, int Bottom) safeArea;

    public WindowInsets OnApplyWindowInsets(View view, WindowInsets insets)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var bars = WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout();
            var safe = insets.GetInsets(bars);
            var padding = insets.GetInsets(bars | WindowInsets.Type.Ime());
            if (view.PaddingLeft != padding.Left || view.PaddingTop != padding.Top ||
                view.PaddingRight != padding.Right || view.PaddingBottom != padding.Bottom)
            {
                view.SetPadding(padding.Left, padding.Top, padding.Right, padding.Bottom);
            }
            var stable = (safe.Left, safe.Top, safe.Right, safe.Bottom);
            if (stable != safeArea)
            {
                safeArea = stable;
                onChanged();
            }
            onKeyboardInset(Math.Max(0, padding.Bottom - safe.Bottom));
        }
        return insets;
    }
}
