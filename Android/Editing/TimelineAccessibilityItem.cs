using Android.Graphics;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record TimelineAccessibilityItem(string Key, string Label, Rect Bounds, bool Selected = false,
    Action? Activate = null, Action? ShowMenu = null, Action<int>? Adjust = null, string? ResourceName = null);
