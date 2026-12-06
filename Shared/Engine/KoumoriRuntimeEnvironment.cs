using System.Runtime.InteropServices;

namespace AegiNext.Mobile.Engine;

internal static partial class KoumoriRuntimeEnvironment
{
    internal static void DisableTelemetry()
    {
        const string NAME = "ORT_DISABLE_TELEMETRY";
        var result = OperatingSystem.IsIOS() || OperatingSystem.IsMacOS()
            ? SetAppleEnvironment(NAME, "1", 1)
            : OperatingSystem.IsAndroid() ? SetAndroidEnvironment(NAME, "1", 1) : 0;
        if (result != 0)
        {
            throw new InvalidOperationException("Could not disable ONNX Runtime telemetry.");
        }
    }

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetAppleEnvironment(string name, string value, int overwrite);

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetAndroidEnvironment(string name, string value, int overwrite);
}
