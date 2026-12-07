using Android.Content;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectScriptSourceInput(Context context) : EditText(context)
{
    internal event Action? SelectionChanged;
    internal event Action? CompositionFinished;

    internal bool IsComposing => EditableText is { } buffer && BaseInputConnection.GetComposingSpanStart(buffer) >= 0;

    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        var connection = base.OnCreateInputConnection(outAttrs);
        return connection is null ? null : new EffectScriptInputConnection(connection, () =>
            Post(() => CompositionFinished?.Invoke()));
    }

    protected override void OnSelectionChanged(int selStart, int selEnd)
    {
        base.OnSelectionChanged(selStart, selEnd);
        SelectionChanged?.Invoke();
    }
}
