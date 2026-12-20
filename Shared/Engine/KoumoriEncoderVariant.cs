using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AegiNext.Mobile.Engine;

internal sealed record KoumoriEncoderVariant(string Path, string Sha256, string Precision, string? ValidationStatus, string Stamp)
{
    internal static async Task<KoumoriEncoderVariant?> ReadAsync(string? root, string backend, KoumoriModelIdentity model, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        var directory = System.IO.Path.GetFullPath(root);
        if (!File.Exists(System.IO.Path.Combine(directory, "variant.json")))
        {
            directory = System.IO.Path.Combine(directory, backend);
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

        var path = KoumoriModelIdentity.ResolveFile(directory, manifest.GetProperty("encoderFile").GetString());
        var precision = manifest.GetProperty("precision").GetString() ?? throw new InvalidDataException("The encoder precision is missing.");
        if (precision is not ("fp16" or "mixed-fp16" or "int8" or "mixed-int8-int16" or "fp32" or "uint8" or "uint16-uint8" or "mixed-uint8-uint16"))
        {
            throw new InvalidDataException("The Koumori encoder variant precision is unsupported.");
        }

        var stamp = new StringBuilder(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        KoumoriModelIdentity.AppendFileStamp(stamp, path);
        var validationStatus = manifest.TryGetProperty("validationStatus", out var status) && status.ValueKind == JsonValueKind.String
            ? status.GetString() : null;
        return new(path, hash.ToLowerInvariant(), precision, validationStatus, stamp.ToString());
    }

    internal async Task VerifyAsync(CancellationToken token)
    {
        await using var stream = File.OpenRead(Path);
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
        if (!string.Equals(digest, Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The Koumori encoder variant checksum does not match.");
        }
    }
}
