using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Mobile.Engine;

internal static class KoumoriAutoQualification
{
    private const string APPROVALS_RESOURCE = "AegiNext.Mobile.KoumoriAccelerationApprovals.json";
    private const string QNN_RUNTIME_RESOURCE = "AegiNext.Mobile.QnnRuntimeInputs.json";
    private const string NOT_APPROVED = "No validated acceleration configuration is approved for this device and model.";
    // Revise these identifiers when provider options affecting numerical results or graph placement change.
    private const string QNN_CONFIGURATION = "qnn-htp-fp16-embedded-context-v1";
    private const string COREML_CONFIGURATION = "coreml-mlprogram-ane-static-v1";
    private const string COREML_NATIVE_CONFIGURATION = "coreml-native-ane-precompiled-v1";

    internal static string? RejectionReason(MobileKoumoriOptions options, MobileKoumoriBackend backend,
        KoumoriModelIdentity model, KoumoriEncoderVariant? variant)
    {
        if (variant is not null && variant.ValidationStatus != "passed")
        {
            return "The Koumori encoder variant has not passed validation.";
        }

        var encoderSha256 = variant?.Sha256 ?? model.EncoderSha256;
        if (string.IsNullOrWhiteSpace(options.DeviceIdentity) || string.IsNullOrWhiteSpace(encoderSha256))
        {
            return NOT_APPROVED;
        }

        try
        {
            using var approvals = JsonDocument.Parse(ReadResource(APPROVALS_RESOURCE));
            if (!TryReadApprovals(approvals.RootElement, out var entries) || entries.GetArrayLength() == 0)
            {
                return NOT_APPROVED;
            }

            string platform;
            string backendName;
            string configuration;
            string? runtimeIdentity;
            if (backend == MobileKoumoriBackend.Qnn && OperatingSystem.IsAndroid())
            {
                platform = "android";
                backendName = "qnn";
                configuration = QNN_CONFIGURATION;
                runtimeIdentity = QnnRuntimeIdentity(options);
            }
            else if (backend == MobileKoumoriBackend.CoreMl && OperatingSystem.IsIOS())
            {
                platform = "ios";
                backendName = "coreml";
                configuration = COREML_CONFIGURATION;
                runtimeIdentity = "coreml-system";
            }
            else if (backend == MobileKoumoriBackend.CoreMlNative && OperatingSystem.IsIOS())
            {
                platform = "ios";
                backendName = "coreml-native";
                configuration = COREML_NATIVE_CONFIGURATION;
                runtimeIdentity = "coreml-system";
            }
            else
            {
                return NOT_APPROVED;
            }

            if (runtimeIdentity is null)
            {
                return "The QNN runtime does not match the packaged native inputs.";
            }

            var identity = new KoumoriAccelerationIdentity(platform, backendName, options.DeviceIdentity,
                model.ManifestSha256, encoderSha256, OrtEnv.Instance().GetVersionString(), runtimeIdentity,
                configuration, options.RequireFullEncoderOffload);
            return HasApproval(approvals.RootElement, identity) ? null : NOT_APPROVED;
        }
        catch (Exception error) when (KoumoriEncoderRuntime.CanFallback(error))
        {
            return $"Could not verify acceleration qualification: {error.Message}";
        }
    }

    internal static bool HasApproval(JsonElement document, KoumoriAccelerationIdentity identity)
    {
        if (!TryReadApprovals(document, out var approvals))
        {
            return false;
        }

        return approvals.EnumerateArray().Any(approval => approval.ValueKind == JsonValueKind.Object
            && Matches(approval, "platform", identity.Platform)
            && Matches(approval, "backend", identity.Backend)
            && Matches(approval, "deviceIdentity", identity.DeviceIdentity)
            && Matches(approval, "modelManifestSha256", identity.ModelManifestSha256)
            && Matches(approval, "encoderSha256", identity.EncoderSha256)
            && Matches(approval, "ortVersion", identity.OrtVersion)
            && Matches(approval, "runtimeIdentity", identity.RuntimeIdentity)
            && Matches(approval, "configuration", identity.Configuration)
            && approval.TryGetProperty("requireFullEncoderOffload", out var strict)
            && strict.ValueKind == (identity.RequireFullEncoderOffload ? JsonValueKind.True : JsonValueKind.False));
    }

    private static bool TryReadApprovals(JsonElement document, out JsonElement approvals)
    {
        approvals = default;
        return document.ValueKind == JsonValueKind.Object
            && document.TryGetProperty("schemaVersion", out var version)
            && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var schema) && schema == 1
            && document.TryGetProperty("approvals", out approvals) && approvals.ValueKind == JsonValueKind.Array;
    }

    private static bool Matches(JsonElement approval, string name, string expected)
    {
        return approval.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && string.Equals(value.GetString(), expected, StringComparison.Ordinal);
    }

    private static string? QnnRuntimeIdentity(MobileKoumoriOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.QnnProviderLibraryPath)
            || string.IsNullOrWhiteSpace(options.QnnBackendLibraryPath)
            || string.IsNullOrWhiteSpace(options.QnnSkeletonDirectory))
        {
            return null;
        }

        var directory = Path.GetFullPath(options.QnnSkeletonDirectory);
        if (Path.GetFullPath(options.QnnProviderLibraryPath) != Path.Combine(directory, "libonnxruntime_providers_qnn.so")
            || Path.GetFullPath(options.QnnBackendLibraryPath) != Path.Combine(directory, "libQnnHtp.so"))
        {
            return null;
        }

        var manifest = ReadResource(QNN_RUNTIME_RESOURCE);
        using var document = JsonDocument.Parse(manifest);
        var libraries = document.RootElement.GetProperty("libraries");
        foreach (var name in new[] { "libonnxruntime_providers_qnn.so", "libQnnHtp.so" })
        {
            var expected = libraries.GetProperty(name).GetProperty("sha256").GetString();
            using var stream = File.OpenRead(Path.Combine(directory, name));
            if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)), expected, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        // The verified package manifest binds every shipped QNN/QAIRT native input, including DSP skeletons.
        return Convert.ToHexStringLower(SHA256.HashData(manifest));
    }

    private static byte[] ReadResource(string name)
    {
        using var stream = typeof(KoumoriAutoQualification).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException("Missing Koumori acceleration qualification resource.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
