using Android.Content;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleSelectionEditText(Context context) : EditText(context)
{
    internal event Action? SelectionChanged;
    private IInputConnection? connection;
    private (int Start, int Length)? change;
    private Action<string, int, int>? committed;
    internal bool IsComposing => EditableText is { } buffer && BaseInputConnection.GetComposingSpanStart(buffer) >= 0;
    internal bool Editing => change != null || IsComposing;

    internal void TrackEdits(Action<string, int, int> update)
    {
        committed = update;
        BeforeTextChanged += (_, args) => change ??= (args.Start, args.BeforeCount);
        TextChanged += (_, _) => Publish();
    }

    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        connection = base.OnCreateInputConnection(outAttrs);
        return connection == null ? null : new EffectScriptInputConnection(connection, () => Post(Publish));
    }

    internal void FinishComposition()
    {
        if (IsComposing)
        {
            connection?.FinishComposingText();
        }
        Publish();
    }

    private void Publish()
    {
        if (IsComposing || change is not { } range)
        {
            return;
        }
        change = null;
        committed?.Invoke(Text ?? "", range.Start, range.Length);
    }

    protected override void OnSelectionChanged(int selStart, int selEnd)
    {
        base.OnSelectionChanged(selStart, selEnd);
        if (!Editing)
        {
            SelectionChanged?.Invoke();
        }
    }
}
