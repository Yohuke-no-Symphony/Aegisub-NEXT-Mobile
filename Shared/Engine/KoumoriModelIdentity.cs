using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AegiNext.Mobile.Engine;

internal sealed record KoumoriModelIdentity(string Directory, string ModelId, string? EncoderSha256, string ManifestSha256, string Stamp)
{
    internal IReadOnlyList<string> Files { get; private init; } = [];

    internal static async Task<KoumoriModelIdentity> ReadAsync(string directory, CancellationToken token)
    {
        var root = Path.GetFullPath(directory);
        var manifestPath = Path.Combine(root, "manifest.json");
        if (new FileInfo(manifestPath).LinkTarget is not null)
        {
            throw new InvalidDataException("Koumori manifest cannot be a symbolic link.");
        }

        var data = await File.ReadAllBytesAsync(manifestPath, token).ConfigureAwait(false);
        var digest = Convert.ToHexStringLower(SHA256.HashData(data));
        using var json = JsonDocument.Parse(data);
        var manifest = json.RootElement;
        var modelId = manifest.GetProperty("modelId").GetString() ?? throw new InvalidDataException("Koumori model ID is missing.");
        var encoderSha256 = manifest.TryGetProperty("encoderSha256", out var encoder) ? encoder.GetString() : null;
        var stamp = new StringBuilder(root).Append('|').Append(digest);
        var files = new HashSet<string>(StringComparer.Ordinal) { manifestPath };
        foreach (var key in new[] { "modelFile", "frontendFile", "decoderFile", "encoderFile", "encoderFrontendFile", "encoderLicenseFile", "snapModelFile" })
        {
            if (manifest.TryGetProperty(key, out var file) && file.ValueKind == JsonValueKind.String)
            {
                var path = ResolveFile(root, file.GetString());
                files.Add(path);
                AppendFileStamp(stamp, path);
            }
        }

        return new(root, modelId, encoderSha256, digest, stamp.ToString()) { Files = files.ToArray() };
    }

    internal static string ResolveFile(string root, string? filename)
    {
        if (string.IsNullOrWhiteSpace(filename) || filename != Path.GetFileName(filename) ||
            filename.Contains('/') || filename.Contains('\\') || filename.Contains(':') || filename.Contains('\0') || filename is "." or "..")
        {
            throw new InvalidDataException("Koumori package files must be direct children of their directory.");
        }

        var path = Path.Combine(root, filename);
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException("Koumori package files cannot be symbolic links.");
        }

        return path;
    }

    internal static void AppendFileStamp(StringBuilder stamp, string path)
    {
        var file = new FileInfo(path);
        stamp.Append('|').Append(path).Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks);
    }
}
