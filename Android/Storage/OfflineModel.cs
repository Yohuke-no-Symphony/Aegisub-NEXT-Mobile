using Android.Content;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class OfflineModel
{
    private static readonly SemaphoreSlim gate = new(1);

    internal static async Task<string> InstallAsync(Context context, CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            using var input = context.Assets!.Open("Koumori/manifest.json");
            using var copy = new MemoryStream();
            await input.CopyToAsync(copy, cancellation).ConfigureAwait(false);
            var bytes = copy.ToArray();
            var version = Convert.ToHexString(SHA256.HashData(bytes));
            var path = Path.Combine(context.FilesDir!.AbsolutePath, "models", version);
            if (File.Exists(Path.Combine(path, "manifest.json")))
            {
                return path;
            }
            var manifest = EngineJson.Object(bytes);
            var stage = path + ".install";
            Directory.CreateDirectory(stage);
            try
            {
                foreach (var key in new[] { "model", "snapModel", "encoder", "frontend", "encoderFrontend", "decoder", "encoderLicense" })
                {
                    var name = (string)manifest[key + "File"]!;
                    if (name != Path.GetFileName(name))
                    {
                        throw new InvalidDataException("离线模型文件名无效。");
                    }
                    using var asset = context.Assets.Open("Koumori/" + name);
                    using var target = File.Create(Path.Combine(stage, name));
                    await asset.CopyToAsync(target, cancellation).ConfigureAwait(false);
                    target.Position = 0;
                    var hash = await SHA256.HashDataAsync(target, cancellation).ConfigureAwait(false);
                    if (!Convert.ToHexString(hash).Equals((string?)manifest[key + "Sha256"], StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("Koumori 模型校验失败：" + name);
                    }
                }
                await File.WriteAllBytesAsync(Path.Combine(stage, "manifest.json"), bytes, cancellation).ConfigureAwait(false);
                Directory.Move(stage, path);
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    Directory.Delete(stage, true);
                }
            }
            return path;
        }
        finally
        {
            gate.Release();
        }
    }
}
