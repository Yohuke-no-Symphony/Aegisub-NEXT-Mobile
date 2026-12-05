using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal static class EngineParameters
{
    internal static ImmutableDictionary<string, EffectScriptParameterValue>? Read(JsonElement request, EffectScript script)
    {
        var fields = request.Field("parameters");
        if (fields.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        var result = ImmutableDictionary.CreateBuilder<string, EffectScriptParameterValue>(StringComparer.Ordinal);
        if (fields.ValueKind == JsonValueKind.Object)
        {
            var declared = script.Parameters.ToDictionary(parameter => parameter.Name, StringComparer.Ordinal);
            foreach (var field in fields.EnumerateObject())
            {
                if (!declared.TryGetValue(field.Name, out var parameter))
                {
                    throw new InvalidDataException($"Unknown effect parameter: {field.Name}.");
                }

                result.Add(field.Name, Parse(parameter.Kind, field.Value));
            }
        }
        else
        {
            foreach (var parameter in fields.EnumerateArray())
            {
                var kind = Enum.Parse<EffectScriptParameterKind>(parameter.RequiredString("kind"), ignoreCase: true);
                result.Add(parameter.RequiredString("key"), Parse(kind, parameter.GetProperty("value")));
            }
        }

        return result.ToImmutable();
    }

    private static EffectScriptParameterValue Parse(EffectScriptParameterKind kind, JsonElement value) => kind switch
    {
        EffectScriptParameterKind.NUMBER => EffectScriptParameterValue.FromNumber(value.GetDecimal()),
        EffectScriptParameterKind.BOOLEAN => EffectScriptParameterValue.FromBoolean(value.GetBoolean()),
        EffectScriptParameterKind.STRING => EffectScriptParameterValue.FromString(value.GetString() ?? string.Empty),
        EffectScriptParameterKind.DURATION => EffectScriptParameterValue.FromDuration(EngineRequest.Time(value)),
        EffectScriptParameterKind.VECTOR2 => EffectScriptParameterValue.FromAnimation(AnimationValue.FromVector(
            new(value.GetProperty("x").GetDouble(), value.GetProperty("y").GetDouble()))),
        EffectScriptParameterKind.VECTOR3 => EffectScriptParameterValue.FromAnimation(AnimationValue.FromVector3(
            new(value.GetProperty("x").GetDouble(), value.GetProperty("y").GetDouble(), value.GetProperty("z").GetDouble()))),
        EffectScriptParameterKind.COLOR => EffectScriptParameterValue.FromAnimation(AnimationValue.FromColor(
            EngineStyle.ParseColor(value.GetString()) ?? throw new InvalidDataException("Missing color."))),
        _ => throw new InvalidDataException("Unknown effect parameter kind.")
    };

    internal static void Write(Utf8JsonWriter writer, ImmutableDictionary<string, EffectScriptParameterValue> parameters)
    {
        writer.WriteStartArray("parameters");
        foreach (var (key, value) in parameters.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("key", key);
            writer.WriteString("kind", value.Kind.ToString());
            switch (value.Kind)
            {
                case EffectScriptParameterKind.NUMBER:
                    writer.WriteNumber("value", value.Number);
                    break;
                case EffectScriptParameterKind.BOOLEAN:
                    writer.WriteBoolean("value", value.Boolean);
                    break;
                case EffectScriptParameterKind.DURATION:
                    EngineSnapshot.WriteTime(writer, "value", value.Duration);
                    break;
                case EffectScriptParameterKind.VECTOR2:
                case EffectScriptParameterKind.VECTOR3:
                    var vector = value.Animation!.Value;
                    writer.WriteStartObject("value");
                    writer.WriteNumber("x", vector.GetComponent(0));
                    writer.WriteNumber("y", vector.GetComponent(1));
                    if (value.Kind == EffectScriptParameterKind.VECTOR3)
                    {
                        writer.WriteNumber("z", vector.GetComponent(2));
                    }
                    writer.WriteEndObject();
                    break;
                case EffectScriptParameterKind.COLOR:
                    writer.WriteString("value", EngineStyle.ToHex(value.Animation!.Value.Color));
                    break;
                default:
                    writer.WriteString("value", value.Text);
                    break;
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }
}
