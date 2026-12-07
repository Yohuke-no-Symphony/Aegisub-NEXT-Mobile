using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;
#if AEGINEXT_SHARED_RENDERER
using AegiNext.Rendering.Fonts;
#endif

namespace AegiNext.Mobile.Engine;

internal sealed class MobileLibraryFonts : IFontFamilySource, IFontFamilyValidator
{
    public Task<FontFamilyBundle> CaptureAsync(string familyName, EmbeddedSubtitleFont? primaryFont = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The transfer service checks the app's complete private families before asking for another source.
        throw new InvalidDataException($"应用库缺少完整字体族：{familyName}。");
    }

    public void Validate(FontFamilyBundle family)
    {
#if AEGINEXT_SHARED_RENDERER
        new FontFamilyValidator().Validate(family);
#else
        FontFamilyBundleValidator.Validate(family);
#endif
    }
}
