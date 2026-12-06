using Android.Content;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleSelectionEditText(Context context) : EditText(context)
{
    internal event Action? SelectionChanged;

    protected override void OnSelectionChanged(int selStart, int selEnd)
    {
        base.OnSelectionChanged(selStart, selEnd);
        SelectionChanged?.Invoke();
    }
}
