using Android.Views.InputMethods;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectScriptInputConnection(IInputConnection target, Action changed) : InputConnectionWrapper(target, false)
{
    public override bool FinishComposingText()
    {
        var result = base.FinishComposingText();
        changed();
        return result;
    }
}
