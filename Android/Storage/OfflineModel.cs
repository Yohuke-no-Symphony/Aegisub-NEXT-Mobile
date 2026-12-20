using Android.Content;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class OfflineModel
{
    private static readonly SemaphoreSlim gate = new(1);

    internal static async Task<(string ModelDirectory, string EncoderVariantDirectory)> InstallAsync(Context context,
        CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var bytes = await ReadAssetAsync(context, "Koumori/manifest.json", cancellation).ConfigureAwait(false);
            var version = Convert.ToHexString(SHA256.HashData(bytes));
            var models = Path.Combine(context.FilesDir!.AbsolutePath, "models");
            var path = Path.Combine(models, version);
            var manifest = EngineJson.Object(bytes);
            if (!File.Exists(Path.Combine(path, "manifest.json")))
            {
                await InstallBaseAsync(context, path, manifest, bytes, cancellation).ConfigureAwait(false);
            }
            try
            {
                var variant = await InstallVariantAsync(context, models, version, manifest, cancellation)
                    .ConfigureAwait(false);
                return (path, variant);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or Java.IO.IOException)
            {
                global::Android.Util.Log.Warn("AegiNextKoumori", $"Optional encoder variant unavailable: {error.Message}");
                return (path, string.Empty);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task InstallBaseAsync(Context context, string path, JsonObject manifest, byte[] bytes,
        CancellationToken cancellation)
    {
        var stage = path + ".install-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var key in new[] { "model", "snapModel", "encoder", "frontend", "encoderFrontend", "decoder", "encoderLicense" })
            {
                var name = (string)manifest[key + "File"]!;
                await CopyVerifiedAsync(context, "Koumori/", stage, name, (string)manifest[key + "Sha256"]!,
                    cancellation).ConfigureAwait(false);
            }
            await File.WriteAllBytesAsync(Path.Combine(stage, "manifest.json"), bytes, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            Directory.Move(stage, path);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    private static async Task<string> InstallVariantAsync(Context context, string models, string version,
        JsonObject manifest, CancellationToken cancellation)
    {
        const string ASSET_DIRECTORY = "Koumori/Variants/qnn";
        if (context.Assets!.List(ASSET_DIRECTORY)?.Contains("variant.json", StringComparer.Ordinal) != true)
        {
            return string.Empty;
        }

        var bytes = await ReadAssetAsync(context, ASSET_DIRECTORY + "/variant.json", cancellation).ConfigureAwait(false);
        var variant = EngineJson.Object(bytes);
        if ((int?)variant["schemaVersion"] != 1 || (string?)variant["backend"] != "qnn" ||
            (string?)variant["baseModelId"] != (string?)manifest["modelId"] ||
            !string.Equals((string?)variant["baseEncoderSha256"], (string?)manifest["encoderSha256"],
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Koumori encoder variant does not match the installed base model.");
        }

        // A variant uses a separate immutable cache identity. The base model remains reusable when the variant changes.
        var variantVersion = Convert.ToHexString(SHA256.HashData(bytes));
        var root = Path.Combine(models, "variants", version, variantVersion);
        var path = Path.Combine(root, "qnn");
        if (!File.Exists(Path.Combine(path, "variant.json")))
        {
            var stage = root + ".install-" + Guid.NewGuid().ToString("N");
            var stageBackend = Path.Combine(stage, "qnn");
            Directory.CreateDirectory(stageBackend);
            try
            {
                var name = (string?)variant["encoderFile"] ?? throw new InvalidDataException("Missing encoder variant file.");
                var hash = (string?)variant["encoderSha256"] ?? throw new InvalidDataException("Missing encoder variant checksum.");
                await CopyVerifiedAsync(context, ASSET_DIRECTORY + "/", stageBackend, name, hash, cancellation)
                    .ConfigureAwait(false);
                await File.WriteAllBytesAsync(Path.Combine(stageBackend, "variant.json"), bytes, cancellation)
                    .ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                Directory.Move(stage, root);
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    Directory.Delete(stage, true);
                }
            }
        }
        return root;
    }

    private static async Task<byte[]> ReadAssetAsync(Context context, string name, CancellationToken cancellation)
    {
        using var input = context.Assets!.Open(name);
        using var copy = new MemoryStream();
        await input.CopyToAsync(copy, cancellation).ConfigureAwait(false);
        return copy.ToArray();
    }

    private static async Task CopyVerifiedAsync(Context context, string assetPrefix, string directory, string name,
        string expectedHash, CancellationToken cancellation)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name.Contains('\\'))
        {
            throw new InvalidDataException("离线模型文件名无效。");
        }
        using var asset = context.Assets!.Open(assetPrefix + name);
        using var target = File.Create(Path.Combine(directory, name));
        await asset.CopyToAsync(target, cancellation).ConfigureAwait(false);
        target.Position = 0;
        var hash = await SHA256.HashDataAsync(target, cancellation).ConfigureAwait(false);
        if (!Convert.ToHexString(hash).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Koumori 模型校验失败：" + name);
        }
    }
}
