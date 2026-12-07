using System.Globalization;
using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal static class EngineStyle
{
    internal static SubtitleStyle Apply(SubtitleStyle style, JsonElement patch)
    {
        if (patch.ValueKind == JsonValueKind.Undefined)
        {
            return style;
        }

        var inline = Inline(patch);
        var updated = inline.ApplyTo(style);
        if (patch.OptionalString("position") is { } position)
        {
            var alignment = Enum.Parse<TextAlignment>(position, ignoreCase: true);
            updated = updated with { Alignment = alignment, TextAlign = null };
        }

        return updated;
    }

    internal static SubtitleInlineStyleOverride Inline(JsonElement patch) => new()
    {
        FontFamily = patch.OptionalString("fontFamily"),
        FontSize = patch.OptionalDouble("fontSize"),
        Bold = patch.OptionalBool("bold"),
        Italic = patch.OptionalBool("italic"),
        Underline = patch.OptionalBool("underline"),
        Strikethrough = patch.OptionalBool("strikethrough"),
        LetterSpacing = patch.OptionalDouble("letterSpacing"),
        FillBlur = patch.OptionalDouble("fillBlur"),
        StrokeBlur = patch.OptionalDouble("outlineBlur"),
        ShadowOffset = patch.OptionalDouble("shadowX") is { } x && patch.OptionalDouble("shadowY") is { } y ? new(x, y) : null,
        ShadowBlur = patch.OptionalDouble("shadowBlur"),
        ShadowColor = ParseColor(patch.OptionalString("shadowColorHex")),
        StrokeWidth = patch.OptionalDouble("outlineWidth"),
        Fill = ParseColor(patch.OptionalString("colorHex")),
        Stroke = ParseColor(patch.OptionalString("outlineColorHex"))
    };

    internal static void Write(Utf8JsonWriter writer, SubtitleStyle style)
    {
        writer.WriteStartObject();
        writer.WriteString("fontFamily", style.FontFamily);
        writer.WriteNumber("fontSize", style.FontSize);
        writer.WriteBoolean("bold", style.Bold);
        writer.WriteBoolean("italic", style.Italic);
        writer.WriteBoolean("underline", style.Underline);
        writer.WriteNumber("outlineWidth", style.StrokeWidth);
        writer.WriteString("colorHex", ToHex(style.Fill));
        writer.WriteString("outlineColorHex", ToHex(style.Stroke));
        writer.WriteString("position", style.Alignment.ToString());
        WriteAdditional(writer, SubtitleInlineStyleOverride.FromStyle(style));
        writer.WriteEndObject();
    }

    internal static void Write(Utf8JsonWriter writer, SubtitleInlineStyleOverride style)
    {
        writer.WriteStartObject();
        if (style.FontFamily is { } family)
        {
            writer.WriteString("fontFamily", family);
        }
        if (style.FontSize is { } size)
        {
            writer.WriteNumber("fontSize", size);
        }
        if (style.Bold is { } bold)
        {
            writer.WriteBoolean("bold", bold);
        }
        if (style.Italic is { } italic)
        {
            writer.WriteBoolean("italic", italic);
        }
        if (style.Underline is { } underline)
        {
            writer.WriteBoolean("underline", underline);
        }
        if (style.StrokeWidth is { } width)
        {
            writer.WriteNumber("outlineWidth", width);
        }
        if (style.Fill is { } fill)
        {
            writer.WriteString("colorHex", ToHex(fill));
        }
        if (style.Stroke is { } stroke)
        {
            writer.WriteString("outlineColorHex", ToHex(stroke));
        }

        WriteAdditional(writer, style);
        writer.WriteEndObject();
    }

    private static void WriteAdditional(Utf8JsonWriter writer, SubtitleInlineStyleOverride style)
    {
        if (style.Strikethrough is { } strike)
        {
            writer.WriteBoolean("strikethrough", strike);
        }
        if (style.LetterSpacing is { } spacing)
        {
            writer.WriteNumber("letterSpacing", spacing);
        }
        if (style.FillBlur is { } fillBlur)
        {
            writer.WriteNumber("fillBlur", fillBlur);
        }
        if (style.StrokeBlur is { } outlineBlur)
        {
            writer.WriteNumber("outlineBlur", outlineBlur);
        }
        if (style.ShadowOffset is { } offset)
        {
            writer.WriteNumber("shadowX", offset.X);
            writer.WriteNumber("shadowY", offset.Y);
        }
        if (style.ShadowBlur is { } blur)
        {
            writer.WriteNumber("shadowBlur", blur);
        }
        if (style.ShadowColor is { } shadow)
        {
            writer.WriteString("shadowColorHex", ToHex(shadow));
        }
    }

    internal static SceneColor? ParseColor(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var digits = value.AsSpan();
        if (digits.StartsWith("#", StringComparison.Ordinal))
        {
            digits = digits[1..];
        }

        if (digits.Length is not (6 or 8) ||
            !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgba))
        {
            throw new InvalidDataException("Color must use #RRGGBB or #RRGGBBAA.");
        }

        if (digits.Length == 6)
        {
            rgba = rgba << 8 | 255;
        }

        return new(Linear((rgba >> 24) / 255.0), Linear(((rgba >> 16) & 255) / 255.0),
            Linear(((rgba >> 8) & 255) / 255.0), (rgba & 255) / 255.0);
    }

    internal static string ToHex(SceneColor color)
    {
        var red = Quantize(Srgb(color.Red));
        var green = Quantize(Srgb(color.Green));
        var blue = Quantize(Srgb(color.Blue));
        var alpha = Quantize(color.Alpha);
        return alpha == 255 ? $"#{red:X2}{green:X2}{blue:X2}" : $"#{red:X2}{green:X2}{blue:X2}{alpha:X2}";
    }

    private static double Linear(double value) => value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);

    private static double Srgb(double value) => value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1.0 / 2.4) - 0.055;

    private static int Quantize(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 255);
}
