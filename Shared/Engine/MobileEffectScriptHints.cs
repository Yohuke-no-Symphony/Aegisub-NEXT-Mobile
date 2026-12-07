using System.Text.Json;
using AegiNext.Core.Effects;

namespace AegiNext.Mobile.Engine;

internal static class MobileEffectScriptHints
{
    private static readonly Lazy<JsonElement> entries = new(Load);

    internal static string Text(EffectScriptCompletionHint hint, bool english)
    {
        return entries.Value.GetProperty(hint.ToString()).GetProperty(english ? "en" : "zh").GetString()!;
    }

    private static JsonElement Load()
    {
        using var stream = typeof(MobileEffectScriptHints).Assembly.GetManifestResourceStream("AegiNext.Mobile.EffectScriptHints.json")!;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}
