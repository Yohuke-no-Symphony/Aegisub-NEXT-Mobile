using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Koumori;
using AegiNext.Mobile.Engine;

namespace AegiNext.Mobile.KoumoriSession.Tests;

[Collection("Koumori resident model")]
public sealed class KoumoriNativeEncoderTests
{
    [KoumoriSessionFixtureFact]
    public async Task ExternalEncoderDoesNotLoadTheOriginalOnnxEncoderAndIsReused()
    {
        using var fixture = new KoumoriSessionFixture();
        var manifest = ReplaceModelPayload(fixture.ModelDirectory, "encoderFile", "encoderSha256");
        var compiled = CreateVariant(fixture.ModelDirectory, manifest["modelId"]!.GetValue<string>(),
            manifest["encoderSha256"]!.GetValue<string>());
        var encoder = new FixtureExternalEncoder();
        var loads = 0;
        await using (var session = new MobileKoumoriSession(new MobileKoumoriOptions
        {
            Backend = MobileKoumoriBackend.CoreMlNative,
            ExternalEncoderFactory = path =>
            {
                Assert.Equal(compiled, path);
                loads++;
                return encoder;
            }
        }))
        {
            using var first = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
            using var second = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
            Assert.Equal("coreml-native", first.RootElement.GetProperty("backend").GetString());
            Assert.False(first.RootElement.GetProperty("reusedSession").GetBoolean());
            Assert.True(second.RootElement.GetProperty("reusedSession").GetBoolean());
            Assert.Equal(first.RootElement.GetProperty("segments").GetRawText(), second.RootElement.GetProperty("segments").GetRawText());
            Assert.Equal(first.RootElement.GetProperty("boundaries").GetRawText(), second.RootElement.GetProperty("boundaries").GetRawText());
            Assert.Equal(1, loads);
            Assert.Equal(2, encoder.Calls);
        }
        Assert.True(encoder.Disposed);
    }

    [KoumoriSessionFixtureFact]
    public async Task PartialExternalEncoderOutputRestartsOnCpuAndDisposesTheEncoder()
    {
        using var fixture = new KoumoriSessionFixture();
        var model = await KoumoriModelIdentity.ReadAsync(fixture.ModelDirectory, default);
        CreateVariant(fixture.ModelDirectory, model.ModelId, model.EncoderSha256!);
        var encoder = new FixtureExternalEncoder(complete: false);
        using var reference = JsonDocument.Parse(await MobileKoumori.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        await using var session = new MobileKoumoriSession(new MobileKoumoriOptions
        {
            Backend = MobileKoumoriBackend.CoreMlNative,
            ExternalEncoderFactory = _ => encoder
        });
        using var result = JsonDocument.Parse(await session.AnalyzeAsync(fixture.ModelDirectory, fixture.PcmPath, fixture.SampleCount));
        Assert.Equal("coreml-native", result.RootElement.GetProperty("requestedBackend").GetString());
        Assert.Equal("cpu", result.RootElement.GetProperty("backend").GetString());
        Assert.NotEmpty(result.RootElement.GetProperty("fallbackReason").GetString()!);
        Assert.Equal(reference.RootElement.GetProperty("segments").GetRawText(), result.RootElement.GetProperty("segments").GetRawText());
        Assert.Equal(reference.RootElement.GetProperty("boundaries").GetRawText(), result.RootElement.GetProperty("boundaries").GetRawText());
        Assert.Equal(1, encoder.Calls);
        Assert.True(encoder.Disposed);
    }

    [KoumoriSessionFixtureFact]
    public async Task ExternalEncoderIsDisposedWhenLoadingASubsequentHeadFails()
    {
        using var fixture = new KoumoriSessionFixture();
        ReplaceModelPayload(fixture.ModelDirectory, "snapModelFile", "snapModelSha256");
        var encoder = new FixtureExternalEncoder();
        await Assert.ThrowsAsync<Microsoft.ML.OnnxRuntime.OnnxRuntimeException>(async () =>
        {
            await using var analyzer = await KoumoriAnalyzer.LoadExternalEncoderAsync(fixture.ModelDirectory, () => encoder);
        });
        Assert.True(encoder.Disposed);
    }

    [KoumoriSessionFixtureFact]
    public async Task ExternalEncoderIsDisposedWhenModelLoadingIsCancelled()
    {
        using var fixture = new KoumoriSessionFixture();
        using var cancellation = new CancellationTokenSource();
        var encoder = new FixtureExternalEncoder();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await using var analyzer = await KoumoriAnalyzer.LoadExternalEncoderAsync(fixture.ModelDirectory, () =>
            {
                cancellation.Cancel();
                return encoder;
            }, cancellation.Token);
        });
        Assert.True(encoder.Disposed);
    }

    [Fact]
    public async Task CompiledModelRequiresAnExactFileSetAndValidHashes()
    {
        var directory = Directory.CreateTempSubdirectory("koumori-native-variant-");
        try
        {
            var model = new KoumoriModelIdentity(directory.FullName, "model-id", "base-encoder", "base-manifest", "stamp");
            var compiled = CreateVariant(directory.FullName, model.ModelId, model.EncoderSha256!);
            var variants = Path.Combine(directory.FullName, "Variants");
            var variant = await KoumoriEncoderVariant.ReadAsync(variants, "coreml-native", model, default);
            Assert.NotNull(variant);
            await variant!.VerifyAsync(default);
            var weights = Path.Combine(compiled, "weights", "weight.bin");
            File.AppendAllText(weights, "changed");
            var changed = await KoumoriEncoderVariant.ReadAsync(variants, "coreml-native", model, default);
            Assert.NotEqual(variant.Stamp, changed!.Stamp);
            await Assert.ThrowsAsync<InvalidDataException>(() => changed.VerifyAsync(default));
            File.WriteAllText(Path.Combine(compiled, "extra.bin"), "unexpected");
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                KoumoriEncoderVariant.ReadAsync(variants, "coreml-native", model, default));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task CompiledModelRejectsSymbolicLinksAndEscapingManifestPaths()
    {
        var directory = Directory.CreateTempSubdirectory("koumori-native-variant-");
        try
        {
            var model = new KoumoriModelIdentity(directory.FullName, "model-id", "base-encoder", "base-manifest", "stamp");
            var compiled = CreateVariant(directory.FullName, model.ModelId, model.EncoderSha256!);
            var variants = Path.Combine(directory.FullName, "Variants");
            if (!OperatingSystem.IsWindows())
            {
                var weights = Path.Combine(compiled, "weights", "weight.bin");
                var outside = Path.Combine(directory.FullName, "weight.bin");
                File.Move(weights, outside);
                File.CreateSymbolicLink(weights, outside);
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    KoumoriEncoderVariant.ReadAsync(variants, "coreml-native", model, default));
            }
            var manifestPath = Path.Combine(variants, "coreml-native", "variant.json");
            var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            manifest["files"]!["../outside.bin"] = new string('0', 64);
            File.WriteAllText(manifestPath, manifest.ToJsonString());
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                KoumoriEncoderVariant.ReadAsync(variants, "coreml-native", model, default));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static JsonNode ReplaceModelPayload(string root, string fileProperty, string hashProperty)
    {
        var manifestPath = Path.Combine(root, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        var bytes = Encoding.UTF8.GetBytes("verified bytes, deliberately not an ONNX model");
        File.WriteAllBytes(Path.Combine(root, manifest[fileProperty]!.GetValue<string>()), bytes);
        manifest[hashProperty] = Convert.ToHexStringLower(SHA256.HashData(bytes));
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        return manifest;
    }

    private static string CreateVariant(string root, string modelId, string baseEncoderSha256)
    {
        var directory = Path.Combine(root, "Variants", "coreml-native");
        var compiled = Path.Combine(directory, "encoder.mlmodelc");
        Directory.CreateDirectory(Path.Combine(compiled, "weights"));
        File.WriteAllText(Path.Combine(compiled, "model.mil"), "fixture");
        File.WriteAllText(Path.Combine(compiled, "weights", "weight.bin"), "weights");
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var relative in new[] { "model.mil", "weights/weight.bin" })
        {
            files.Add(relative, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(compiled, relative)))));
        }
        var identity = string.Concat(files.Select(file => $"{file.Key}\0{file.Value}\n"));
        File.WriteAllText(Path.Combine(directory, "variant.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            backend = "coreml-native",
            baseModelId = modelId,
            baseEncoderSha256,
            encoderFile = "encoder.mlmodelc",
            encoderSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity))),
            precision = "fp16",
            validationStatus = "candidate",
            files
        }));
        return compiled;
    }
}
