using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Mobile.Engine;

namespace AegiNext.Mobile.KoumoriSession.Tests;

public sealed class KoumoriAutoQualificationTests
{
    private static readonly KoumoriAccelerationIdentity identity = new(
        "android", "qnn", "QTI|test-soc|test-build", "base-manifest", "effective-encoder",
        "test-ort", "test-runtime", "qnn-htp-fp16-embedded-context-v1", true);

    [Fact]
    public void UnqualifiedDeviceHasNoEmbeddedApproval()
    {
        using var stream = typeof(MobileKoumoriSession).Assembly.GetManifestResourceStream("AegiNext.Mobile.KoumoriAccelerationApprovals.json");
        Assert.NotNull(stream);
        using var document = JsonDocument.Parse(stream!);
        Assert.False(KoumoriAutoQualification.HasApproval(document.RootElement, identity));
    }

    [Fact]
    public void ApprovalMatchesEveryPartOfTheAccelerationIdentity()
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            approvals = new[]
            {
                new
                {
                    platform = identity.Platform,
                    backend = identity.Backend,
                    deviceIdentity = identity.DeviceIdentity,
                    modelManifestSha256 = identity.ModelManifestSha256,
                    encoderSha256 = identity.EncoderSha256,
                    ortVersion = identity.OrtVersion,
                    runtimeIdentity = identity.RuntimeIdentity,
                    configuration = identity.Configuration,
                    requireFullEncoderOffload = true
                }
            }
        }));

        Assert.True(KoumoriAutoQualification.HasApproval(document.RootElement, identity));
        foreach (var other in new[]
        {
            identity with { Platform = "ios" },
            identity with { Backend = "coreml" },
            identity with { DeviceIdentity = "QTI|test-soc|other-build" },
            identity with { ModelManifestSha256 = "different-model" },
            identity with { EncoderSha256 = "different-encoder" },
            identity with { OrtVersion = "different-ort" },
            identity with { RuntimeIdentity = "different-runtime" },
            identity with { Configuration = "different-provider-options" },
            identity with { RequireFullEncoderOffload = false }
        })
        {
            Assert.False(KoumoriAutoQualification.HasApproval(document.RootElement, other));
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"schemaVersion\":2,\"approvals\":[]}")]
    [InlineData("{\"schemaVersion\":1,\"approvals\":{}}")]
    [InlineData("{\"schemaVersion\":1,\"approvals\":[{}]}")]
    public void InvalidOrEmptyApprovalDataFailsClosed(string json)
    {
        using var document = JsonDocument.Parse(json);
        Assert.False(KoumoriAutoQualification.HasApproval(document.RootElement, identity));
    }

    [Theory]
    [InlineData("candidate")]
    [InlineData("failed")]
    [InlineData(null)]
    public void UnvalidatedEncoderVariantCannotBeUsedByAuto(string? validationStatus)
    {
        var model = new KoumoriModelIdentity("model", "model-id", "base-encoder", "base-manifest", "stamp");
        var variant = new KoumoriEncoderVariant("encoder.onnx", "effective-encoder", "fp16", validationStatus, "stamp");
        var options = new MobileKoumoriOptions { DeviceIdentity = identity.DeviceIdentity };
        Assert.Contains("has not passed validation", KoumoriAutoQualification.RejectionReason(options,
            MobileKoumoriBackend.Qnn, model, variant)!);
    }

    [Fact]
    public async Task CandidateVariantCanStillBeReadAndChecksumVerified()
    {
        var directory = Directory.CreateTempSubdirectory("koumori-qualification-");
        try
        {
            var payload = new byte[] { 1, 2, 3 };
            var encoderSha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
            await File.WriteAllBytesAsync(Path.Combine(directory.FullName, "encoder.onnx"), payload);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "variant.json"), JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                backend = "qnn",
                baseModelId = "model-id",
                baseEncoderSha256 = "base-encoder",
                encoderSha256,
                encoderFile = "encoder.onnx",
                precision = "fp16",
                validationStatus = "candidate"
            }));
            var model = new KoumoriModelIdentity("model", "model-id", "base-encoder", "base-manifest", "stamp");
            var variant = await KoumoriEncoderVariant.ReadAsync(directory.FullName, "qnn", model, default);
            Assert.NotNull(variant);
            Assert.Equal("candidate", variant!.ValidationStatus);
            await variant.VerifyAsync(default);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
