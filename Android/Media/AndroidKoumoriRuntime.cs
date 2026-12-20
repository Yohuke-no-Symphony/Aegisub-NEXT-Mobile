using System.Runtime.InteropServices;
using AegiNext.Mobile.Engine;
using Android.Content;
using Android.OS;
using Android.Util;

namespace AegiNext.Mobile.AndroidApp;

internal static partial class AndroidKoumoriRuntime
{
    private const string ADSP_LIBRARY_PATH = "ADSP_LIBRARY_PATH";
    private const string QNN_PROVIDER = "libonnxruntime_providers_qnn.so";
    private const string QNN_HTP = "libQnnHtp.so";
    private const string LOG_TAG = "AegiNext.Koumori";

    internal static MobileKoumoriOptions CreateOptions(
        Context context,
        string? encoderVariantDirectory = null,
        bool diagnostics = false,
        MobileKoumoriBackend backend = MobileKoumoriBackend.Auto,
        bool requireFullEncoderOffload = false)
    {
        string? providerPath = null;
        string? backendPath = null;
        string? skeletonDirectory = null;
        var manufacturer = Build.SocManufacturer;
        var nativeDirectory = context.ApplicationInfo?.NativeLibraryDir;
        if ((backend is MobileKoumoriBackend.Auto or MobileKoumoriBackend.Qnn) && IsQualcomm(manufacturer))
        {
            if (!string.IsNullOrEmpty(nativeDirectory)
                && File.Exists(Path.Combine(nativeDirectory, QNN_PROVIDER))
                && File.Exists(Path.Combine(nativeDirectory, QNN_HTP))
                && File.Exists(Path.Combine(nativeDirectory, "libQnnHtpPrepare.so"))
                && File.Exists(Path.Combine(nativeDirectory, "libQnnSystem.so"))
                && SetAdspLibraryPath(nativeDirectory))
            {
                providerPath = Path.Combine(nativeDirectory, QNN_PROVIDER);
                backendPath = Path.Combine(nativeDirectory, QNN_HTP);
                skeletonDirectory = nativeDirectory;
            }
            else
            {
                Log.Warn(LOG_TAG, "QNN HTP native inputs are unavailable.");
            }
        }

        var cache = context.CacheDir?.AbsolutePath;
        return new MobileKoumoriOptions
        {
            Backend = backend,
            CacheDirectory = cache is null ? null : Path.Combine(cache, "koumori-ep"),
            QnnProviderLibraryPath = providerPath,
            QnnBackendLibraryPath = backendPath,
            QnnSkeletonDirectory = skeletonDirectory,
            EncoderVariantDirectory = encoderVariantDirectory,
            DeviceIdentity = $"{manufacturer}|{Build.SocModel}|{Build.Fingerprint}",
            Diagnostics = diagnostics,
            RequireFullEncoderOffload = requireFullEncoderOffload
        };
    }

    private static bool IsQualcomm(string? manufacturer)
    {
        return manufacturer is not null
            && (manufacturer.Equals("QTI", StringComparison.OrdinalIgnoreCase)
                || manufacturer.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase));
    }

    private static bool SetAdspLibraryPath(string nativeDirectory)
    {
        // FastRPC resolves DSP skeletons through this semicolon-delimited native environment variable.
        var current = Marshal.PtrToStringUTF8(GetNativeEnvironment(ADSP_LIBRARY_PATH));
        if (current?.Split(';').Contains(nativeDirectory, StringComparer.Ordinal) == true)
        {
            return true;
        }

        var path = string.IsNullOrEmpty(current) ? nativeDirectory : $"{nativeDirectory};{current}";
        return SetNativeEnvironment(ADSP_LIBRARY_PATH, path, 1) == 0;
    }

    [LibraryImport("libc", EntryPoint = "getenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetNativeEnvironment(string name);

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetNativeEnvironment(string name, string value, int overwrite);
}
