using System.Text;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class EngineJson
{
    internal static byte[] Bytes(JsonNode value) => Encoding.UTF8.GetBytes(value.ToJsonString());

    internal static JsonObject Object(byte[] bytes) => JsonNode.Parse(bytes)?.AsObject() ?? throw new InvalidDataException("引擎没有返回工程数据。");

    internal static JsonObject Time(double seconds) => new()
    {
        ["numerator"] = (long)Math.Round(seconds * 1_000_000),
        ["denominator"] = 1_000_000
    };

    internal static double Seconds(JsonNode? time)
    {
        return (time?["numerator"]?.GetValue<double>() ?? 0) / Math.Max(1, time?["denominator"]?.GetValue<double>() ?? 1);
    }
}
