using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private const long MAX_RENDER_ASSET_BYTES = 256L * 1024 * 1024;

    private byte[] FreezeExport(JsonElement request)
    {
        var destination = Path.GetFullPath(request.RequiredString("target"));
        var sourceDirectory = request.OptionalString("projectDirectory");
        var document = ExportDocument(request);
        var needed = document.Layers.Select(layer => layer.Image?.AssetId).OfType<Guid>().ToHashSet();
        foreach (var subtitle in document.Subtitles)
        {
            if (subtitle.Style.FontAssetId is { } embeddedFont)
            {
                needed.Add(embeddedFont);
            }
            foreach (var span in subtitle.InlineSpans)
            {
                if (span.Style.FontAssetId is { } inlineFont)
                {
                    needed.Add(inlineFont);
                }
            }
        }

        var assets = document.Assets.Select(asset => needed.Contains(asset.Id)
            ? CopyExportAsset(asset, sourceDirectory, destination)
            : asset).ToImmutableArray();
        var snapshot = document with { Assets = assets };

        var library = request.OptionalString("directory");
        if (library is not null && document.Subtitles.Length > 0)
        {
            FreezeExportFonts(library, destination);
        }
        return ProjectStore.Serialize(snapshot);
    }

    private static ProjectAsset CopyExportAsset(ProjectAsset asset, string? sourceDirectory, string destination)
    {
        string? source = null;
        if (asset.Kind == ProjectAssetKind.IMAGE && asset.Sha256 is { } version)
        {
            var cached = ImageContentSnapshotLocation.Resolve(version);
            if (File.Exists(cached))
            {
                source = cached;
            }
        }
        source ??= ProjectAssetLocation.Resolve(asset, sourceDirectory ??
            throw new InvalidOperationException("无法读取压制使用的工程资源。请先打开工程所在目录。"));

        var extension = Path.GetExtension(source);
        if (extension.Length > 16 || extension.Skip(1).Any(character => !char.IsAsciiLetterOrDigit(character)))
        {
            extension = string.Empty;
        }
        var relative = $"render-assets/{asset.Id:N}{extension}";
        var target = Path.Combine(destination, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (input.Length > MAX_RENDER_ASSET_BYTES)
            {
                throw new InvalidDataException("压制使用的字体或图像资源超过 256 MiB。");
            }
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            input.CopyTo(output);
            if (asset.Sha256 is { } expected)
            {
                output.Position = 0;
                var digest = Convert.ToHexString(SHA256.HashData(output));
                if (!string.Equals(digest, expected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("压制使用的工程资源内容已发生变化。");
                }
            }
        }
        return asset with
        {
            RelativePath = relative,
            ExternalPath = null,
            Storage = ProjectAssetStorage.MANAGED,
            Sha256 = null
        };
    }

    private static void FreezeExportFonts(string library, string destination)
    {
        var source = Path.GetFullPath(library);
        var fonts = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(source))!, "fonts");
        var families = EffectLibraryRepository.LoadFontFamiliesAsync(source, fonts).GetAwaiter().GetResult();
        if (families.IsEmpty)
        {
            return;
        }
        using var frozen = new EffectLibraryRepository(Path.Combine(destination, "library"));
        frozen.LoadAsync().GetAwaiter().GetResult();
        frozen.UpdateAsync(frozen.Snapshot.Revision, current => current with { FontFamilies = families }).GetAwaiter().GetResult();
    }
}
