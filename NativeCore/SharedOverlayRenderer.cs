using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed class SharedOverlayRenderer : IDisposable
{
    private static readonly Lazy<SystemFontCatalog> systemFonts = new(static () => new SystemFontCatalog());
    private ProjectSceneRenderer? renderer;
    private LinearRenderSurface? target;
    private string? directory;
    private Guid fontRevision;

    internal byte[] Render(ProjectDocument document, MediaTime time, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> privateFonts, Guid requestedFontRevision)
    {
        var requestedDirectory = Path.TrimEndingDirectorySeparator(projectDirectory ?? AppContext.BaseDirectory);
        if (renderer is null || directory != requestedDirectory || fontRevision != requestedFontRevision)
        {
            var resolver = new DirectoryProjectAssetResolver(requestedDirectory);
            var catalog = privateFonts.IsDefaultOrEmpty
                ? systemFonts.Value
                : new SystemFontCatalog(privateFonts, systemFonts.Value);
            var replacement = new ProjectSceneRenderer(resolver, catalog);
            renderer?.Dispose();
            renderer = replacement;
            directory = requestedDirectory;
            fontRevision = requestedFontRevision;
        }

        var info = new RenderSurfaceInfo(document.Width, document.Height, (float)document.ReferenceWhiteNits);
        if (target?.Info != info)
        {
            var replacement = new LinearRenderSurface(info);
            target?.Dispose();
            target = replacement;
        }

        renderer.RenderInto(document, time, target!);
        return target!.CopySrgbBgra();
    }

    public void Dispose()
    {
        target?.Dispose();
        renderer?.Dispose();
    }
}
