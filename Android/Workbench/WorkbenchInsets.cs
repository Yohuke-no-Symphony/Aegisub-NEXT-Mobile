using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchInsets(Action onChanged) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
{
    public WindowInsets OnApplyWindowInsets(View view, WindowInsets insets)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var padding = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime());
            if (view.PaddingLeft != padding.Left || view.PaddingTop != padding.Top ||
                view.PaddingRight != padding.Right || view.PaddingBottom != padding.Bottom)
            {
                view.SetPadding(padding.Left, padding.Top, padding.Right, padding.Bottom);
                onChanged();
            }
        }
        return insets;
    }
}
