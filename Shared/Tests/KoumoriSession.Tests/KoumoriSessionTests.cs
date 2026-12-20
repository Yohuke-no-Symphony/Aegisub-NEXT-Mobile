using System.Text.Json;
using AegiNext.Mobile.Engine;

namespace AegiNext.Mobile.KoumoriSession.Tests;

[Collection("Koumori resident model")]
public sealed class KoumoriSessionTests
{
    [KoumoriSessionFixtureFact]
    public async Task AutoWithoutAnApprovalProducesTheOriginalCpuPrediction()
    {
        using var fixture = new KoumoriSessionFixture();
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { DeviceIdentity = "unapproved-test-device" });
        using var result = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        using var reference = JsonDocument.Parse(await MobileKoumori.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.Equal("cpu", result.RootElement.GetProperty("backend").GetString());
        Assert.Equal(reference.RootElement.GetProperty("segments").GetRawText(), result.RootElement.GetProperty("segments").GetRawText());
        Assert.Equal(reference.RootElement.GetProperty("boundaries").GetRawText(), result.RootElement.GetProperty("boundaries").GetRawText());
    }

    [KoumoriSessionFixtureFact]
    public async Task ReusesVerifiedModelAndReloadsWhenSourceChanges()
    {
        using var fixture = new KoumoriSessionFixture();
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Cpu });
        using var first = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        using var second = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.Equal("cpu", first.RootElement.GetProperty("backend").GetString());
        Assert.False(first.RootElement.GetProperty("reusedSession").GetBoolean());
        Assert.True(second.RootElement.GetProperty("reusedSession").GetBoolean());
        Assert.Equal(first.RootElement.GetProperty("segments").GetRawText(), second.RootElement.GetProperty("segments").GetRawText());
        Assert.Equal(first.RootElement.GetProperty("boundaries").GetRawText(), second.RootElement.GetProperty("boundaries").GetRawText());

        var encoder = Path.Combine(fixture.ModelDirectory, "encoder.onnx");
        File.SetLastWriteTimeUtc(encoder, File.GetLastWriteTimeUtc(encoder).AddMinutes(1));
        using var reloaded = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.False(reloaded.RootElement.GetProperty("reusedSession").GetBoolean());
        Assert.Equal(first.RootElement.GetProperty("segments").GetRawText(), reloaded.RootElement.GetProperty("segments").GetRawText());
    }

    [KoumoriSessionFixtureFact]
    public async Task UnavailableQnnRunsCpuAndPreservesTheVerifiedPrediction()
    {
        using var fixture = new KoumoriSessionFixture();
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Qnn });
        using var result = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        using var reference = JsonDocument.Parse(await MobileKoumori.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.Equal("qnn", result.RootElement.GetProperty("requestedBackend").GetString());
        Assert.Equal("cpu", result.RootElement.GetProperty("backend").GetString());
        Assert.NotEmpty(result.RootElement.GetProperty("fallbackReason").GetString()!);
        Assert.Equal(reference.RootElement.GetProperty("segments").GetRawText(), result.RootElement.GetProperty("segments").GetRawText());
        Assert.Equal(reference.RootElement.GetProperty("boundaries").GetRawText(), result.RootElement.GetProperty("boundaries").GetRawText());
    }

    [KoumoriSessionFixtureFact]
    public async Task RemovingInvalidVariantInvalidatesTheCachedFallback()
    {
        using var fixture = new KoumoriSessionFixture();
        var variant = Path.Combine(fixture.ModelDirectory, "Variants", "qnn");
        Directory.CreateDirectory(variant);
        File.WriteAllText(Path.Combine(variant, "variant.json"),
            """{"schemaVersion":1,"baseModelId":"different-model","baseEncoderSha256":"invalid","backend":"qnn"}""");
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Qnn });
        using var invalid = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.Equal("cpu", invalid.RootElement.GetProperty("backend").GetString());
        Assert.Contains("variant", invalid.RootElement.GetProperty("fallbackReason").GetString()!);
        using var removed = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount,
            encoderVariantDirectory: string.Empty));
        Assert.False(removed.RootElement.GetProperty("reusedSession").GetBoolean());
        Assert.Contains("QNN provider", removed.RootElement.GetProperty("fallbackReason").GetString()!);
    }

    [KoumoriSessionFixtureFact]
    public async Task ACancelledRequestCannotPoisonTheReusableSession()
    {
        using var fixture = new KoumoriSessionFixture();
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Cpu });
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount,
                new CancelOnProgress(cancellation), cancellation.Token);
        });
        using var result = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.True(result.RootElement.GetProperty("reusedSession").GetBoolean());
    }

    [KoumoriSessionFixtureFact]
    public async Task AnotherWorkbenchEvictsThePreviousResidentModel()
    {
        using var fixture = new KoumoriSessionFixture();
        var options = new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Cpu };
        await using var first = new MobileKoumoriSession(options);
        await using var second = new MobileKoumoriSession(options);
        await first.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount);
        await second.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount);
        using var reacquired = JsonDocument.Parse(await first.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.False(reacquired.RootElement.GetProperty("reusedSession").GetBoolean());
    }

    [KoumoriSessionFixtureFact]
    public async Task MemoryPressureWaitsForAnalysisThenReleasesTheModel()
    {
        using var fixture = new KoumoriSessionFixture();
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions { Backend = MobileKoumoriBackend.Cpu });
        Task? release = null;
        await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount,
            new InlineProgress(_ => release ??= session.ReleaseIdleAsync().AsTask()));
        Assert.NotNull(release);
        await release!;
        using var next = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.False(next.RootElement.GetProperty("reusedSession").GetBoolean());
    }
}
