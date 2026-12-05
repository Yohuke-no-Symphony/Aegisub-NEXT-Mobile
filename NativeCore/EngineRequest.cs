using System.Text.Json;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal static class EngineRequest
{
    internal static JsonElement Field(this JsonElement request, string name)
    {
        return request.TryGetProperty(name, out var item) && item.ValueKind != JsonValueKind.Null ? item : default;
    }

    internal static string RequiredString(this JsonElement request, string name) =>
        request.OptionalString(name) ?? throw new InvalidDataException($"Missing {name}.");

    internal static string? OptionalString(this JsonElement request, string name) =>
        request.Field(name) is { ValueKind: not JsonValueKind.Undefined } value ? value.GetString() : null;

    internal static Guid RequiredId(this JsonElement request, string name) =>
        request.OptionalId(name) ?? throw new InvalidDataException($"Missing {name}.");

    internal static Guid? OptionalId(this JsonElement request, string name) =>
        request.Field(name) is { ValueKind: not JsonValueKind.Undefined } value ? value.GetGuid() : null;

    internal static int RequiredInt(this JsonElement request, string name) =>
        request.OptionalInt(name) ?? throw new InvalidDataException($"Missing {name}.");

    internal static int? OptionalInt(this JsonElement request, string name) =>
        request.Field(name) is { ValueKind: not JsonValueKind.Undefined } value ? value.GetInt32() : null;

    internal static bool? OptionalBool(this JsonElement request, string name) =>
        request.Field(name) is { ValueKind: not JsonValueKind.Undefined } value ? value.GetBoolean() : null;

    internal static double? OptionalDouble(this JsonElement request, string name) =>
        request.Field(name) is { ValueKind: not JsonValueKind.Undefined } value ? value.GetDouble() : null;

    internal static MediaTime RequiredTime(this JsonElement request, string name) =>
        request.OptionalTime(name) ?? throw new InvalidDataException($"Missing {name}.");

    internal static MediaTime? OptionalTime(this JsonElement request, string name) =>
        request.Field(name) is { ValueKind: not JsonValueKind.Undefined } value ? Time(value) : null;

    internal static MediaTime Time(JsonElement value) => new(value.GetProperty("numerator").GetInt64(), value.GetProperty("denominator").GetInt64());
}
