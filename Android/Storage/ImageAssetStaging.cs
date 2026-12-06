using System.Security.Cryptography;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ImageAssetStaging(string localRoot) : IDisposable
{
    private readonly string directory = Path.Combine(localRoot, $".image-import-{Guid.NewGuid():N}");
    private readonly List<string> created = [];
    private bool accepted;

    internal string Next(string fileName) => Path.Combine(Directory.CreateDirectory(Path.Combine(directory, Guid.NewGuid().ToString("N"))).FullName, fileName);

    internal async Task<string> PlaceLinkedInput(string source, string? projectPath, string cache,
        HashSet<string> reservedPaths, CancellationToken token)
    {
        var hash = await Hash(source, token);
        if (projectPath is not null)
        {
            if (File.Exists(projectPath))
            {
                if (await Hash(projectPath, token) == hash)
                {
                    return projectPath;
                }
            }
            else if (!reservedPaths.Contains(projectPath))
            {
                return Publish(source, projectPath, token);
            }
        }
        var target = Path.Combine(cache, "accepted-images", hash, Path.GetFileName(source));
        if (!File.Exists(target))
        {
            return Publish(source, target, token);
        }
        if (await Hash(target, token) != hash)
        {
            throw new IOException("图片版本缓存的内容指纹不匹配。");
        }
        return target;
    }

    internal void Accept() => accepted = true;

    public void Dispose()
    {
        if (!accepted)
        {
            foreach (var path in created)
            {
                File.Delete(path);
            }
        }
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private string Publish(string source, string target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(source, target);
        created.Add(target);
        return target;
    }

    private static async Task<string> Hash(string path, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token));
    }
}
