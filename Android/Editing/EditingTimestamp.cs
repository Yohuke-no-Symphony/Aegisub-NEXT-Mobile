using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal readonly record struct EditingTimestamp(long Numerator, long Denominator) : IComparable<EditingTimestamp>
{
    internal static EditingTimestamp Zero => new(0, 1);
    internal double Seconds => (double)Numerator / Denominator;

    internal static EditingTimestamp From(JsonNode? node)
    {
        if (node == null)
        {
            return Zero;
        }
        return new(long.Parse(node.Text("numerator"), CultureInfo.InvariantCulture),
            long.Parse(node.Text("denominator"), CultureInfo.InvariantCulture));
    }

    internal static EditingTimestamp FromSeconds(double seconds)
    {
        const double MAXIMUM = (long.MaxValue / 2) / 1_000_000d;
        var safe = double.IsFinite(seconds) ? Math.Clamp(seconds, -MAXIMUM, MAXIMUM) : 0;
        return new((long)Math.Round(safe * 1_000_000, MidpointRounding.AwayFromZero), 1_000_000);
    }

    internal JsonObject Write() => new() { ["numerator"] = Numerator, ["denominator"] = Denominator };

    public int CompareTo(EditingTimestamp other)
    {
        return ((Int128)Numerator * other.Denominator).CompareTo((Int128)other.Numerator * Denominator);
    }

    public static EditingTimestamp operator +(EditingTimestamp first, EditingTimestamp second)
    {
        return Combine((Int128)first.Numerator * second.Denominator + (Int128)second.Numerator * first.Denominator,
            (Int128)first.Denominator * second.Denominator);
    }

    public static EditingTimestamp operator -(EditingTimestamp first, EditingTimestamp second)
    {
        return Combine((Int128)first.Numerator * second.Denominator - (Int128)second.Numerator * first.Denominator,
            (Int128)first.Denominator * second.Denominator);
    }

    private static EditingTimestamp Combine(Int128 numerator, Int128 denominator)
    {
        var divisor = Int128.Abs(numerator);
        var rest = denominator;
        while (rest != 0)
        {
            (divisor, rest) = (rest, divisor % rest);
        }
        return new(checked((long)(numerator / divisor)), checked((long)(denominator / divisor)));
    }

    internal string Display()
    {
        var scaled = (Int128)Numerator * 1_000;
        var milliseconds = Int128.Abs(scaled / Denominator);
        if (scaled % Denominator != 0 || milliseconds > long.MaxValue)
        {
            return FormattableString.Invariant($"{Numerator}/{Denominator}");
        }
        return FormatMilliseconds(milliseconds);
    }

    internal string DisplayRounded()
    {
        var scaled = Int128.Abs((Int128)Numerator) * 1_000;
        var milliseconds = (scaled + Denominator / 2) / Denominator;
        return FormatMilliseconds(milliseconds);
    }

    private string FormatMilliseconds(Int128 milliseconds)
    {
        var sign = Numerator < 0 ? "-" : "";
        var hours = milliseconds / 3_600_000;
        var minutes = milliseconds / 60_000 % 60;
        var seconds = milliseconds / 1_000 % 60;
        var fraction = milliseconds % 1_000;
        return hours > 0 ? FormattableString.Invariant($"{sign}{hours:00}:{minutes:00}:{seconds:00}.{fraction:000}")
            : FormattableString.Invariant($"{sign}{minutes:00}:{seconds:00}.{fraction:000}");
    }

    internal static EditingTimestamp Parse(string input)
    {
        try
        {
            var text = input.Trim();
            var ratio = text.Split('/');
            if (ratio.Length == 2 && long.TryParse(ratio[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var numerator)
                && long.TryParse(ratio[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var denominator)
                && denominator > 0)
            {
                return new(numerator, denominator);
            }

            var sign = text.StartsWith('-') ? -1 : 1;
            var parts = (text.StartsWith('-') || text.StartsWith('+') ? text[1..] : text).Split(':');
            if (parts.Length > 3)
            {
                throw InvalidTime();
            }
            var seconds = 0L;
            foreach (var part in parts[..^1])
            {
                seconds = checked(seconds * 60 + Digits(part));
            }
            var fraction = parts[^1].Split('.');
            seconds = checked(seconds * 60 + Digits(fraction[0]));
            if (fraction.Length == 1)
            {
                return new(seconds * sign, 1);
            }
            if (fraction.Length != 2 || fraction[1].Length > 18)
            {
                throw InvalidTime();
            }
            denominator = Digits("1" + new string('0', fraction[1].Length));
            return new(checked((seconds * denominator + Digits(fraction[1])) * sign), denominator);
        }
        catch (OverflowException)
        {
            throw InvalidTime();
        }
    }

    private static long Digits(string value)
    {
        if (value.Length == 0 || value.Any(digit => digit is < '0' or > '9')
            || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
        {
            throw InvalidTime();
        }
        return result;
    }

    private static FormatException InvalidTime() => new("请输入有效的时间码。");
}
