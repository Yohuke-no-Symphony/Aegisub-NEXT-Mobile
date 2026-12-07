using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private byte[] LibraryStylePreviewFrame(JsonElement request)
    {
        var (document, _) = BuildLibraryStylePreview(request);
        return EngineSnapshot.Frame(new(document), MediaTime.Zero, convertStyleToCanvasUnits: true);
    }

#if AEGINEXT_SHARED_RENDERER
    private byte[] RenderLibraryStylePreview(JsonElement request)
    {
        var width = request.RequiredInt("previewWidth");
        var height = request.RequiredInt("previewHeight");
        if (width is <= 0 or > 8192 || height is <= 0 or > 8192 || (long)width * height > MAXIMUM_PREVIEW_PIXELS)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "样式预览尺寸无效。");
        }

        var (document, library) = BuildLibraryStylePreview(request);
        var worker = sharedRenderer ??= new(beginRenderScope);
        return worker.Render(document, MediaTime.Zero, null, library.FontFamilies, library.Revision, (width, height));
    }
#endif

    private (ProjectDocument Document, EffectLibrarySnapshot Library) BuildLibraryStylePreview(JsonElement request)
    {
        var library = MobileLibrary(request).ReadSnapshot();
        var preset = MobileEffectLibrary.FindStyle(library.Styles, request.OptionalId("presetId"));
        var subtitle = new SubtitleLine
        {
            Text = request.RequiredString("text"),
            Style = EngineStyle.Apply(preset?.Style ?? new(), request.Field("style"))
        };
        var document = new ProjectDocument
        {
            Subtitles = [subtitle],
            Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = subtitle.Id, End = subtitle.End }]
        };
        return (document, library);
    }
}
