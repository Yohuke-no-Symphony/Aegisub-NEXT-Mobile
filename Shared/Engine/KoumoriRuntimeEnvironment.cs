using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Mobile.Engine;

internal static partial class KoumoriRuntimeEnvironment
{
    private static readonly object providerLock = new();
    private static string? qnnProviderPath;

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

    internal static void RegisterQnnProvider(OrtEnv environment, string libraryPath)
    {
        lock (providerLock)
        {
            if (qnnProviderPath is not null)
            {
                if (qnnProviderPath != libraryPath)
                {
                    throw new InvalidOperationException("A different QNN provider is already registered for this process.");
                }

                return;
            }

            environment.RegisterExecutionProviderLibrary("QNNExecutionProvider", libraryPath);
            qnnProviderPath = libraryPath;
        }
    }

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetAppleEnvironment(string name, string value, int overwrite);

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetAndroidEnvironment(string name, string value, int overwrite);
}
