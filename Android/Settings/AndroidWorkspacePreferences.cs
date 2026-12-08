using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record AndroidWorkspacePreferences
{
    private static readonly string[] workspaceSettings =
    [
        "TimelineClassicTimingEnabled", "TimelineSnapEnabled", "TimelineStepEnabled", "TimelineAutoSeekEnabled",
        "TimelineSpectrumVisible", "TimelineWaveformVisible", "TimelineAudioSnapEnabled", "Koumori.SnapEnabled",
        "MaskSnapEnabled", "SubtitleListHideTimes", "SubtitleListHideDuration"
    ];

    public ImmutableDictionary<string, bool> Toggles { get; init; } = ImmutableDictionary<string, bool>.Empty;
    public string? StyleSection { get; init; }
    public string? EffectSection { get; init; }

    internal static bool IsWorkspaceSetting(string key) => workspaceSettings.Contains(key, StringComparer.Ordinal);

    internal static AndroidWorkspacePreferences FromLegacy(JsonObject settings, string? styleSection, string? effectSection)
    {
        var values = ImmutableDictionary.CreateBuilder<string, bool>();
        foreach (var key in workspaceSettings)
        {
            if (settings.At(key) is JsonValue entry && entry.TryGetValue<bool>(out var value))
            {
                values[key] = value;
            }
        }
        return new() { Toggles = values.ToImmutable(), StyleSection = styleSection, EffectSection = effectSection };
    }

    internal void ApplyTo(JsonObject settings)
    {
        foreach (var key in workspaceSettings)
        {
            var parent = settings;
            var property = key;
            if (key == "Koumori.SnapEnabled")
            {
                settings["Koumori"] ??= new JsonObject();
                parent = settings["Koumori"]!.AsObject();
                property = "SnapEnabled";
            }
            if (Toggles.TryGetValue(key, out var value))
            {
                parent[property] = value;
            }
            else
            {
                parent.Remove(property);
            }
        }
    }
}
