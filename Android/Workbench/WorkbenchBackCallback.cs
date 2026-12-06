using Android.Window;
using System.Runtime.Versioning;

namespace AegiNext.Mobile.AndroidApp;

[SupportedOSPlatform("android33.0")]
internal sealed class WorkbenchBackCallback(Action back) : Java.Lang.Object, IOnBackInvokedCallback
{
    public void OnBackInvoked() => back();
}
