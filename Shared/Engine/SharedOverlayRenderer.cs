using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;
using AegiNext.Rendering.SubtitleFormats;
using AegiNext.SubtitleFormats;
using SkiaSharp;

namespace AegiNext.Mobile.Engine;

internal sealed class SharedOverlayRenderer : IDisposable
{
    private static readonly Lazy<SystemFontCatalog> systemFonts = new(static () => new SystemFontCatalog());
    private ProjectSceneRenderer? renderer;
    private LinearRenderSurface? target;
    private string? directory;
    private Guid fontRevision;

    internal static AssImportResult ImportAss(string text, int width, int height, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> privateFonts)
    {
        var directory = projectDirectory ?? AppContext.BaseDirectory;
        var catalog = ConversionFonts(privateFonts);
        using var measurer = new AssSubtitlePlacementMeasurer(directory, catalog);
        using var sizes = new AssFontSizeResolver(directory, catalog);
        return AssSubtitleFormat.Parse(text, width, height, new AssFontWeightResolver(catalog.Faces),
            measurer, new AssMaskGeometryCombiner(), sizes);
    }

    internal static AssStyleImportResult ImportAssStyles(string text, ImmutableArray<FontFamilyBundle> privateFonts)
    {
        using var sizes = CreateAssStyleSizeResolver(privateFonts);
        return AssSubtitleFormat.ParseStyles(text, sizes);
    }

    internal static AssFontSizeResolver CreateAssStyleSizeResolver(ImmutableArray<FontFamilyBundle> privateFonts) =>
        new(catalog: ConversionFonts(privateFonts));

    internal static SubtitleFormatWriteResult ExportAss(ProjectDocument document, MediaTime offset, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> privateFonts)
    {
        var directory = projectDirectory ?? AppContext.BaseDirectory;
        var catalog = ConversionFonts(privateFonts);
        using var measurer = new AssSubtitlePlacementMeasurer(directory, catalog);
        using var sizes = new AssFontSizeResolver(directory, catalog, document.Assets);
        return AssSubtitleFormat.Write(document, offset, measurer, sizes);
    }

    private static SystemFontCatalog ConversionFonts(ImmutableArray<FontFamilyBundle> privateFonts) =>
        privateFonts.IsDefaultOrEmpty ? systemFonts.Value : new SystemFontCatalog(privateFonts, systemFonts.Value);

    internal byte[] Render(ProjectDocument document, MediaTime time, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> privateFonts, Guid requestedFontRevision, (int Width, int Height)? previewSize)
    {
        var prepared = Prepare(projectDirectory, privateFonts, requestedFontRevision);
        if (previewSize is { } size)
        {
            return prepared.RenderPreviewOverlay(document, time, size.Width, size.Height);
        }

        var info = new RenderSurfaceInfo(document.Width, document.Height, (float)document.ReferenceWhiteNits);
        if (target?.Info != info)
        {
            var replacement = new LinearRenderSurface(info);
            target?.Dispose();
            target = replacement;
        }

        prepared.RenderInto(document, time, target!);
        return target!.CopySrgbBgra();
    }

    internal byte[] RenderBurnInOverlay(ProjectDocument document, MediaTime time, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> privateFonts, Guid requestedFontRevision, int width, int height) =>
        Prepare(projectDirectory, privateFonts, requestedFontRevision).RenderBurnInOverlay(document, time, width, height);

    internal byte[] EditGeometry(ProjectDocument document, MediaTime time, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> privateFonts, Guid requestedFontRevision, Guid? layerId, Guid? rangeId, ScenePoint? hitPoint)
    {
        var prepared = Prepare(projectDirectory, privateFonts, requestedFontRevision);
        var hit = hitPoint is { } point ? prepared.HitTestLayer(document, time, new SKPoint((float)point.X, (float)point.Y)) : null;
        var id = hit ?? layerId;
        var geometry = id is { } selected ? rangeId is { } range && hit is null
            ? prepared.GetAnimationRangeGeometry(document, time, selected, range)
            : prepared.GetLayerGeometry(document, time, selected) : null;
        var snapGeometry = rangeId is not null && id is { } selectedId
            ? prepared.GetLayerGeometry(document, time, selectedId) : geometry;
        ScenePoint[]? snapFrame = null;
        if (snapGeometry is { HasInk: true })
        {
            var projection = snapGeometry.Projection;
            var bounds = snapGeometry.LocalBounds;
            if (projection.M31 != 0 || projection.M32 != 0 || projection.M33 != 1)
            {
                projection = ProjectionMatrix3x3.Identity;
                bounds = snapGeometry.WorldBounds;
            }
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                snapFrame = [projection.Map(new(bounds.Left, bounds.Top)), projection.Map(new(bounds.Right, bounds.Top)),
                    projection.Map(new(bounds.Left, bounds.Bottom))];
            }
        }
        return EngineSnapshot.SceneGeometry(document, time, id, hit,
            geometry?.WorldCorners.Select(point => new ScenePoint(point.X, point.Y)) ?? [], geometry?.ParentProjection, snapFrame);
    }

    private ProjectSceneRenderer Prepare(string? projectDirectory, ImmutableArray<FontFamilyBundle> privateFonts, Guid requestedFontRevision)
    {
        var requestedDirectory = Path.TrimEndingDirectorySeparator(projectDirectory ?? AppContext.BaseDirectory);
        if (renderer is null || directory != requestedDirectory || fontRevision != requestedFontRevision)
        {
            var resolver = new DirectoryProjectAssetResolver(requestedDirectory);
            var catalog = privateFonts.IsDefaultOrEmpty
                ? null
                : new SystemFontCatalog(privateFonts, systemFonts.Value);
            var replacement = new ProjectSceneRenderer(resolver, catalog);
            renderer?.Dispose();
            renderer = replacement;
            directory = requestedDirectory;
            fontRevision = requestedFontRevision;
        }

        return renderer;
    }

    public void Dispose()
    {
        target?.Dispose();
        renderer?.Dispose();
    }
}
