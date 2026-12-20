using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AegiNext.Mobile.Engine;

internal sealed record KoumoriEncoderVariant(string Path, string Sha256, string Precision, string? ValidationStatus, string Stamp,
    IReadOnlyDictionary<string, string>? Files = null)
{
    internal static async Task<KoumoriEncoderVariant?> ReadAsync(string? root, string backend, KoumoriModelIdentity model, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        var directory = System.IO.Path.GetFullPath(root);
        if (backend == "coreml-native")
        {
            RejectDirectoryLink(directory);
        }
        if (!File.Exists(System.IO.Path.Combine(directory, "variant.json")))
        {
            directory = System.IO.Path.Combine(directory, backend);
            if (backend == "coreml-native")
            {
                RejectDirectoryLink(directory);
            }
        }

        var manifestPath = KoumoriModelIdentity.ResolveFile(directory, "variant.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(manifestPath, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes);
        var manifest = document.RootElement;
        var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manifest.ValueKind != JsonValueKind.Object || manifest.EnumerateObject().Any(field => !fields.Add(field.Name)))
        {
            throw new InvalidDataException("The Koumori encoder variant manifest is invalid.");
        }
        if (manifest.GetProperty("schemaVersion").GetInt32() != 1 ||
            manifest.GetProperty("baseModelId").GetString() != model.ModelId ||
            !string.Equals(manifest.GetProperty("baseEncoderSha256").GetString(), model.EncoderSha256, StringComparison.OrdinalIgnoreCase) ||
            manifest.GetProperty("backend").GetString() != backend)
        {
            throw new InvalidDataException("The Koumori encoder variant does not belong to this model and backend.");
        }

        var hash = manifest.GetProperty("encoderSha256").GetString();
        if (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("The Koumori encoder variant hash is invalid.");
        }

        var filename = manifest.GetProperty("encoderFile").GetString();
        IReadOnlyDictionary<string, string>? files = null;
        string path;
        if (backend == "coreml-native")
        {
            if (filename != "encoder.mlmodelc")
            {
                throw new InvalidDataException("The native Koumori encoder must be a compiled Core ML model directory.");
            }
            path = System.IO.Path.Combine(directory, filename);
            files = ReadFiles(manifest, hash);
        }
        else
        {
            path = KoumoriModelIdentity.ResolveFile(directory, filename);
        }
        var precision = manifest.GetProperty("precision").GetString() ?? throw new InvalidDataException("The encoder precision is missing.");
        if (precision is not ("fp16" or "mixed-fp16" or "int8" or "mixed-int8-int16" or "fp32" or "uint8" or "uint16-uint8" or "mixed-uint8-uint16"))
        {
            throw new InvalidDataException("The Koumori encoder variant precision is unsupported.");
        }

        var stamp = new StringBuilder(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        if (files is null)
        {
            KoumoriModelIdentity.AppendFileStamp(stamp, path);
        }
        else
        {
            var actual = EnumerateFiles(path, token);
            ValidateFileSet(files, actual);
            foreach (var file in actual.Values)
            {
                KoumoriModelIdentity.AppendFileStamp(stamp, file.FullName);
            }
        }
        var validationStatus = manifest.TryGetProperty("validationStatus", out var status) && status.ValueKind == JsonValueKind.String
            ? status.GetString() : null;
        return new(path, hash.ToLowerInvariant(), precision, validationStatus, stamp.ToString(), files);
    }

    internal async Task VerifyAsync(CancellationToken token)
    {
        if (Files is not null)
        {
            var actual = EnumerateFiles(Path, token);
            ValidateFileSet(Files, actual);
            foreach (var (relative, checksum) in Files)
            {
                token.ThrowIfCancellationRequested();
                await VerifyFileAsync(actual[relative].FullName, checksum, token).ConfigureAwait(false);
            }
            return;
        }

        await VerifyFileAsync(Path, Sha256, token).ConfigureAwait(false);
    }

    private static async Task VerifyFileAsync(string path, string checksum, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
        if (!string.Equals(digest, checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The Koumori encoder variant checksum does not match.");
        }
    }

    private static IReadOnlyDictionary<string, string> ReadFiles(JsonElement manifest, string expectedHash)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!manifest.TryGetProperty("files", out var entries) || entries.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The compiled Koumori encoder file manifest is missing.");
        }

        foreach (var entry in entries.EnumerateObject())
        {
            var checksum = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : null;
            if (!ValidRelativePath(entry.Name) || checksum is null || checksum.Length != 64 || !checksum.All(Uri.IsHexDigit)
                || !files.TryAdd(entry.Name, checksum.ToLowerInvariant()))
            {
                throw new InvalidDataException("The compiled Koumori encoder file manifest is invalid.");
            }
        }

        var identity = new StringBuilder();
        foreach (var (relative, checksum) in files)
        {
            identity.Append(relative).Append('\0').Append(checksum).Append('\n');
        }
        var actualHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())));
        if (files.Count == 0 || !string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The compiled Koumori encoder manifest checksum does not match.");
        }
        return files;
    }

    private static SortedDictionary<string, FileInfo> EnumerateFiles(string path, CancellationToken token)
    {
        if (!Directory.Exists(path))
        {
            throw new InvalidDataException("The compiled Koumori encoder directory is missing.");
        }

        var files = new SortedDictionary<string, FileInfo>(StringComparer.Ordinal);
        var directories = new Stack<DirectoryInfo>();
        directories.Push(new DirectoryInfo(path));
        while (directories.TryPop(out var directory))
        {
            token.ThrowIfCancellationRequested();
            RejectDirectoryLink(directory.FullName);
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (entry.LinkTarget is not null || (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException("Compiled Koumori encoder files cannot be symbolic links.");
                }
                if (entry is DirectoryInfo child)
                {
                    directories.Push(child);
                }
                else if (entry is FileInfo file)
                {
                    var relative = System.IO.Path.GetRelativePath(path, file.FullName)
                        .Replace(System.IO.Path.DirectorySeparatorChar, '/');
                    if (!ValidRelativePath(relative) || !files.TryAdd(relative, file))
                    {
                        throw new InvalidDataException("Invalid file in the compiled Koumori encoder directory.");
                    }
                }
            }
        }
        return files;
    }

    private static void ValidateFileSet(IReadOnlyDictionary<string, string> expected, SortedDictionary<string, FileInfo> actual)
    {
        if (expected.Count != actual.Count || expected.Keys.Any(name => !actual.ContainsKey(name)))
        {
            throw new InvalidDataException("The compiled Koumori encoder files do not match its manifest.");
        }
    }

    private static bool ValidRelativePath(string path)
    {
        return !string.IsNullOrEmpty(path) && !path.Contains('\\') && !path.Contains(':') && !path.Contains('\0')
            && !path.Contains('\n') && !path.Contains('\r') && !System.IO.Path.IsPathRooted(path)
            && path.Split('/').All(part => part.Length != 0 && part is not ("." or ".."));
    }

    private static void RejectDirectoryLink(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.LinkTarget is not null || (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0))
        {
            throw new InvalidDataException("Compiled Koumori encoder directories cannot be symbolic links.");
        }
    }
}
