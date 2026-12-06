using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchInsets : Java.Lang.Object, View.IOnApplyWindowInsetsListener
{
    public WindowInsets OnApplyWindowInsets(View view, WindowInsets insets)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var padding = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime());
            view.SetPadding(padding.Left, padding.Top, padding.Right, padding.Bottom);
        }
        return insets;
    }
}
