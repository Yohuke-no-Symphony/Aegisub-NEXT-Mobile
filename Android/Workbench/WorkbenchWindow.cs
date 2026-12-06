using Android.App;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal readonly record struct WorkbenchWindow(int Width, int Height, bool Phone, float Density)
{
    internal bool Compact => Phone || Width < WorkbenchDesign.Metric("compactWidth") * Density ||
        Height < WorkbenchDesign.Metric("compactHeight") * Density;
    internal bool LandscapePhone => Phone && Width > Height;
    internal bool HorizontalTimelineTools => !LandscapePhone && Compact;

    internal static WorkbenchWindow Read(Activity activity)
    {
        var resources = activity.Resources!;
        var configuration = resources.Configuration!;
        var density = resources.DisplayMetrics!.Density;
        var phone = configuration.SmallestScreenWidthDp < 600;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var metrics = activity.WindowManager!.CurrentWindowMetrics;
            var bars = WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout();
            var safe = metrics.WindowInsets.GetInsets(bars);
            return new(Math.Max(1, metrics.Bounds.Width() - safe.Left - safe.Right),
                Math.Max(1, metrics.Bounds.Height() - safe.Top - safe.Bottom), phone, density);
        }
        return new(Math.Max(1, (int)Math.Round(configuration.ScreenWidthDp * density)),
            Math.Max(1, (int)Math.Round(configuration.ScreenHeightDp * density)), phone, density);
    }
}
