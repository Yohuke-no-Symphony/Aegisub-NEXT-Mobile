using AegiNext.Application.Presets;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed class MobileEffectScriptPreview(ProjectDocument document, EffectLibrarySnapshot library)
{
    private PreparedProjectScene? scene;

    internal Guid Id { get; } = Guid.NewGuid();
    internal ProjectDocument Document { get; } = document;
    internal EffectLibrarySnapshot Library { get; } = library;
    internal PreparedProjectScene Scene => scene ??= new(Document);

    internal MediaTime Position(MediaTime requested)
    {
        var end = Document.Layers[0].End;
        if (requested >= end)
        {
            var frame = new MediaTimeBase(Document.FrameRate.Denominator, Document.FrameRate.Numerator);
            var index = end.ToTimestamp(frame, MediaTimeRounding.CEILING).Value - 1;
            return new MediaTimestamp(index, frame).ToMediaTime();
        }
        return requested < MediaTime.Zero ? MediaTime.Zero : requested;
    }
}
