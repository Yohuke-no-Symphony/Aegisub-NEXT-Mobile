using System.Text.Json;
using PlatformColor = Android.Graphics.Color;

namespace AegiNext.Mobile.AndroidApp;

internal static class WorkbenchDesign
{
    private static readonly JsonElement Design = Load();

    internal static IReadOnlyList<string> PhonePanels { get; } = Design.GetProperty("phonePanels")
        .EnumerateArray().Select(panel => panel.GetString()!).ToArray();

    internal static float Metric(string key) => Design.GetProperty("metrics").GetProperty(key).GetSingle();

    internal static PlatformColor Color(string key, bool dark)
    {
        var value = Design.GetProperty("colors").GetProperty(key)[dark ? 1 : 0].GetString();
        return PlatformColor.ParseColor("#" + value);
    }

    private static JsonElement Load()
    {
        using var stream = typeof(WorkbenchDesign).Assembly.GetManifestResourceStream("AegiNext.Mobile.workbench-design.json")
            ?? throw new InvalidDataException("The shared workbench design resource is missing.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}
