namespace AegiNext.Mobile.AndroidApp;

internal readonly record struct WorkbenchMenuBounds(int X, int Y, int Width, int Height)
{
    internal WorkbenchMenuBounds Place(int center, int top, int bottom, int desiredWidth, int desiredHeight, int gap)
    {
        var width = Math.Min(Width, desiredWidth);
        var x = Math.Clamp(center - width / 2, X, X + Width - width);
        var below = Math.Clamp(Y + Height - bottom - gap, 0, Height);
        var above = Math.Clamp(top - Y - gap, 0, Height);
        var down = below >= desiredHeight || below >= above;
        var available = down ? below : above;
        if (available == 0)
        {
            // A large accessible target may occupy the entire visible viewport.
            return new(x, Y, width, Math.Min(Height, desiredHeight));
        }
        var height = Math.Min(available, desiredHeight);
        var y = down ? Y + Height - below : Y + above - height;
        return new(x, y, width, height);
    }
}
