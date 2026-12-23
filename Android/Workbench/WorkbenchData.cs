using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class WorkbenchData
{
    internal static string Text(this JsonNode? value, string key, string fallback = "")
    {
        return value?[key]?.ToString() ?? fallback;
    }

    internal static double Number(this JsonNode? value, string key, double fallback = 0)
    {
        return double.TryParse(value.Text(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
            double.IsFinite(number) ? number : fallback;
    }

    internal static bool Flag(this JsonNode? value, string key, bool fallback = false)
    {
        return bool.TryParse(value.Text(key), out var flag) ? flag : fallback;
    }

    internal static IEnumerable<JsonObject> Rows(this JsonNode? node, string key)
    {
        return (node?[key] as JsonArray)?.OfType<JsonObject>() ?? [];
    }

    internal static void RefreshLibraryPresets(this JsonObject state, JsonObject snapshot)
    {
        // Only these fields in EngineSnapshot.State come from the personal library.
        // Replacing the project object here would invalidate ongoing speech reviews.
        state["stylePresets"] = snapshot["stylePresets"]?.DeepClone();
        state["effectPresets"] = snapshot["effectPresets"]?.DeepClone();
    }

    internal static JsonNode? At(this JsonObject node, string path)
    {
        JsonNode? value = node;
        foreach (var key in path.Split('.'))
        {
            value = (value as JsonObject)?[key];
        }
        return value;
    }

    internal static JsonObject Time(double seconds)
    {
        return new()
        {
            ["numerator"] = (long)Math.Round(seconds * 1_000_000),
            ["denominator"] = 1_000_000
        };
    }

    internal static double Seconds(this JsonNode? node)
    {
        if (node is not JsonObject value)
        {
            return double.TryParse(node?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;
        }
        return value.Number("numerator") / Math.Max(1, value.Number("denominator", 1));
    }

    internal static string Clock(double value)
    {
        var seconds = double.IsFinite(value) ? Math.Clamp(value, 0, long.MaxValue / 2d / 1000) : 0;
        var milliseconds = (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
        var hours = milliseconds / 3_600_000;
        var minutes = milliseconds / 60_000 % 60;
        var wholeSeconds = milliseconds / 1000 % 60;
        var fraction = milliseconds % 1000;
        return hours > 0
            ? FormattableString.Invariant($"{hours:D2}:{minutes:D2}:{wholeSeconds:D2}.{fraction:D3}")
            : FormattableString.Invariant($"{minutes:D2}:{wholeSeconds:D2}.{fraction:D3}");
    }

    internal static double ParseTime(string text)
    {
        var seconds = 0d;
        var components = text.Trim().Split(':');
        if (components.Length > 3)
        {
            throw new FormatException("请输入有效的时间码。");
        }
        foreach (var part in components)
        {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
                !double.IsFinite(amount) || amount < 0)
            {
                throw new FormatException("请输入有效的时间码。");
            }
            seconds = seconds * 60 + amount;
        }
        return seconds;
    }

    internal static JsonArray List(IEnumerable<string> values)
    {
        return new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
    }
}
