using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Mobile.Engine;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class RichSubtitleRenderingTests
{
    [Theory]
    [InlineData(TextAlignment.TOP_LEFT, 0)]
    [InlineData(TextAlignment.MIDDLE_CENTER, 0.5)]
    [InlineData(TextAlignment.BOTTOM_RIGHT, 1)]
    public void PaddingExtendsTheSelectionBoxWithoutMovingItsAnchor(TextAlignment alignment, double pivot)
    {
        using var session = new MobileEngineSession();
        var line = new SubtitleLine { Text = "ABC", Style = new() { Alignment = alignment } };
        var layer = new ProjectLayer { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End };
        var plain = Measure(line);
        var padded = Measure(line with { Text = "   ABC   " });
        Assert.True(padded.Width > plain.Width);
        Assert.Equal(plain.Anchor, padded.Anchor, 3);

        (double Width, double Anchor) Measure(SubtitleLine value)
        {
            session.Open(ProjectStore.Serialize(new ProjectDocument { Subtitles = [value], Layers = [layer] }));
            var geometry = JsonSerializer.Deserialize<JsonElement>(session.Query(JsonSerializer.SerializeToUtf8Bytes(
                new { kind = "sceneGeometry", time = new { numerator = 0, denominator = 1 }, layerId = layer.Id })));
            var x = geometry.GetProperty("outline").EnumerateArray().Select(point => point.GetProperty("x").GetDouble()).ToArray();
            var width = x.Max() - x.Min();
            return (width, x.Min() + width * pivot);
        }
    }

    [Theory]
    [InlineData("   ABC   ")]
    [InlineData("   ABC\nDEF   ")]
    [InlineData("   \n ")]
    public void PreviewAndBurnInMatchAtNativeSizeAndWhitespaceRemainsEditable(string text)
    {
        using var session = new MobileEngineSession();
        var line = new SubtitleLine { Text = text };
        var layer = new ProjectLayer { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End };
        var document = new ProjectDocument { Subtitles = [line], Layers = [layer] };
        session.Open(ProjectStore.Serialize(document));
        var time = new { numerator = 0, denominator = 1 };
        var layerId = layer.Id;
        var geometry = JsonSerializer.Deserialize<JsonElement>(session.Query(JsonSerializer.SerializeToUtf8Bytes(
            new { kind = "sceneGeometry", time, layerId })));
        var outline = geometry.GetProperty("outline").EnumerateArray().ToArray();
        Assert.Equal(4, outline.Length);
        var left = outline.Min(point => point.GetProperty("x").GetDouble());
        var right = outline.Max(point => point.GetProperty("x").GetDouble());
        Assert.True(right > left);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var point = new { x = left + 1, y = outline.Average(item => item.GetProperty("y").GetDouble()) };
            var hit = JsonSerializer.Deserialize<JsonElement>(session.Query(JsonSerializer.SerializeToUtf8Bytes(
                new { kind = "sceneGeometry", time, point })));
            Assert.Equal(layerId, hit.GetProperty("hitLayerId").GetGuid());
        }
        var preview = session.Render(JsonSerializer.SerializeToUtf8Bytes(
            new { kind = "render", time, previewWidth = document.Width, previewHeight = document.Height }));
        var burn = session.Render(JsonSerializer.SerializeToUtf8Bytes(
            new { kind = "burnInOverlay", time, outputWidth = document.Width, outputHeight = document.Height }));
        Assert.Equal(document.Width * document.Height * 4, preview.Length);
        Assert.Equal(!string.IsNullOrWhiteSpace(text), preview.Any(value => value != 0));
        Assert.True(preview.AsSpan().SequenceEqual(burn));
        Assert.True(preview.AsSpan().SequenceEqual(session.Render(JsonSerializer.SerializeToUtf8Bytes(new { kind = "render", time }))));
    }
}
