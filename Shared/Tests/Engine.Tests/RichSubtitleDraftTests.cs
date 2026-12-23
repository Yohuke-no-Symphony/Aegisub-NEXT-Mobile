using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Mobile.Engine;

namespace AegiNext.Mobile.Engine.Tests;

public sealed class RichSubtitleDraftTests
{
    [Fact]
    public void ProjectionCommitReopenAndUndoPreserveThreeStatesAndExplicitSpaces()
    {
        using var session = new MobileEngineSession();
        var cue = Append(session, "");
        var id = cue.GetProperty("id").GetGuid();
        var before = session.Save();
        var insertionStyle = new
        {
            body = new { bold = true }, active = new { colorHex = "#C86400" }, inactive = new { outlineWidth = 0 }
        };
        var textEdits = new[]
        {
            new { startIndex = 0, length = 0, text = "  中", insertionStyle },
            new { startIndex = 3, length = 0, text = "\n👩‍💻  ", insertionStyle }
        };
        const string text = "  中\n👩‍💻  ";
        var preview = JsonSerializer.Deserialize<JsonElement>(session.Query(JsonSerializer.SerializeToUtf8Bytes(
            new { kind = "previewSubtitleDraft", id, baseText = "", text, textEdits })));
        Assert.Equal(before, session.Save());
        Assert.Equal(text, preview.GetProperty("text").GetString());
        Assert.Equal(text.Length, Assert.Single(preview.GetProperty("inlineStyles").EnumerateArray()).GetProperty("length").GetInt32());
        var visual = Assert.Single(preview.GetProperty("karaokeStyleSpans").EnumerateArray());
        Assert.Equal("#C86400", visual.GetProperty("active").GetProperty("colorHex").GetString());
        Assert.Equal(0, visual.GetProperty("inactive").GetProperty("outlineWidth").GetDouble());
        Assert.Empty(preview.GetProperty("karaoke").EnumerateArray());
        var actual = Cue(Command(session, new { kind = "replaceText", id, baseText = "", text, textEdits }));
        Assert.True(JsonElement.DeepEquals(preview, actual));
        using var reopened = new MobileEngineSession();
        Assert.True(JsonElement.DeepEquals(preview, Cue(JsonSerializer.Deserialize<JsonElement>(reopened.Open(session.Save())))));
        Assert.True(JsonElement.DeepEquals(cue, Cue(Command(session, new { kind = "undo" }))));
        Assert.True(JsonElement.DeepEquals(preview, Cue(Command(session, new { kind = "redo" }))));
    }

    [Fact]
    public void RepeatedTextKeepsTheActualInsertionOffsetAndClearAffectsOnlyOneState()
    {
        using var session = new MobileEngineSession();
        var id = Append(session, "哈哈").GetProperty("id").GetGuid();
        foreach (var state in new[] { "ACTIVE", "INACTIVE" })
        {
            Command(session, new { kind = "editSubtitleSpan", id, startIndex = 0, length = 2,
                karaokeState = state, style = new { outlineWidth = 2 } });
        }
        var textEdits = new[]
        {
            new { startIndex = 1, length = 0, text = "哈", insertionStyle = new { body = new { bold = true }, active = new { } } }
        };
        var cue = Cue(Command(session, new { kind = "editSubtitleSpan", id, baseText = "哈哈", draftText = "哈哈哈",
            textEdits, startIndex = 2, length = 1, style = new { italic = true } }));
        var spans = cue.GetProperty("inlineStyles");
        Assert.Equal(1, spans[0].GetProperty("startIndex").GetInt32());
        Assert.True(spans[0].GetProperty("style").GetProperty("bold").GetBoolean());
        Assert.True(spans[1].GetProperty("style").GetProperty("italic").GetBoolean());
        var middle = cue.GetProperty("karaokeStyleSpans")[1];
        Assert.False(middle.TryGetProperty("active", out _));
        Assert.Equal(2, middle.GetProperty("inactive").GetProperty("outlineWidth").GetDouble());
        var undone = Cue(Command(session, new { kind = "undo" }));
        Assert.Equal("哈哈", undone.GetProperty("text").GetString());
        Assert.Empty(undone.GetProperty("inlineStyles").EnumerateArray());
    }

    [Fact]
    public void CommittingMultipleNativeEditsPreservesTimingAndAnimationRangeIds()
    {
        using var session = new MobileEngineSession();
        var line = new SubtitleLine
        {
            Text = "哈哈哈",
            Karaoke = [new(0, 2, new(0), new(1), SceneColor.White)],
            InactiveKaraoke = [new(2, 1, new(1), new(2), SceneColor.Black)],
            AnimationRanges = [new(Guid.NewGuid(), 0, 2)]
        };
        var layer = new ProjectLayer { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End };
        session.Open(ProjectStore.Serialize(new ProjectDocument { Subtitles = [line], Layers = [layer] }));
        var id = line.Id;
        var textEdits = new object[]
        {
            new { startIndex = 1, length = 0, text = "哈", insertionStyle = new { body = new { bold = true } } },
            new { startIndex = 2, length = 0, text = "😀", insertionStyle = new { body = new { italic = true } } }
        };
        const string text = "哈哈😀哈哈";
        var preview = JsonSerializer.Deserialize<JsonElement>(session.Query(JsonSerializer.SerializeToUtf8Bytes(
            new { kind = "previewSubtitleDraft", id, baseText = line.Text, text, textEdits })));
        var result = Cue(Command(session, new { kind = "replaceText", id, baseText = line.Text, text, textEdits }));
        Assert.True(JsonElement.DeepEquals(preview, result));
        var saved = Assert.Single(ProjectStore.Deserialize(session.Save()).Subtitles);
        Assert.Equal(line.Karaoke[0] with { Utf16Length = 5 }, Assert.Single(saved.Karaoke));
        Assert.Equal(line.InactiveKaraoke[0] with { Utf16Start = 5 }, Assert.Single(saved.InactiveKaraoke));
        Assert.Equal(line.AnimationRanges[0] with { Utf16Length = 5 }, Assert.Single(saved.AnimationRanges));
        Assert.Equal(new SubtitleInlineSpan(1, 1, new() { Bold = true }), saved.InlineSpans[0]);
        Assert.Equal(new SubtitleInlineSpan(2, 2, new() { Italic = true }), saved.InlineSpans[1]);
        Assert.Equal(line.Text, Cue(Command(session, new { kind = "undo" })).GetProperty("text").GetString());
    }

    [Fact]
    public void OnlyNewGraphemesReceiveStyleAndLegacyTextStillWorks()
    {
        using var session = new MobileEngineSession();
        var id = Append(session, "a").GetProperty("id").GetGuid();
        var result = Cue(Command(session, new { kind = "replaceText", id, startIndex = 1, length = 0,
            text = "\u0301X", insertionStyle = new { body = new { underline = true } } }));
        Assert.Equal(2, Assert.Single(result.GetProperty("inlineStyles").EnumerateArray()).GetProperty("startIndex").GetInt32());
        Assert.Equal("旧", Cue(Command(session, new { kind = "replaceText", id, text = "旧" })).GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("😺", "😺字A", 1, typeof(ArgumentOutOfRangeException))]
    [InlineData("过期", "😺字A", 3, typeof(InvalidDataException))]
    [InlineData("😺", "错误", 3, typeof(InvalidDataException))]
    public void InvalidRangeOrStaleDraftCannotPartiallyCommit(string baseText, string text, int start, Type expected)
    {
        using var session = new MobileEngineSession();
        var id = Append(session, "😺").GetProperty("id").GetGuid();
        var before = session.Save();
        var textEdits = new[] { new { startIndex = 2, length = 0, text = "字" }, new { startIndex = start, length = 0, text = "A" } };
        Assert.Throws(expected, () => Command(session, new { kind = "replaceText", id, baseText, text, textEdits }));
        Assert.Equal(before, session.Save());
    }

    private static JsonElement Append(MobileEngineSession session, string text)
    {
        var tracks = Command(session, new { kind = "appendTrack", name = "字幕" }).GetProperty("tracks");
        var trackId = tracks.EnumerateArray().Last().GetProperty("id").GetGuid();
        return Cue(Command(session, new { kind = "appendCue", trackId, text, start = new { numerator = 0, denominator = 1 } }));
    }

    private static JsonElement Cue(JsonElement state) => state.GetProperty("tracks").EnumerateArray().Last().GetProperty("cues")[0];

    private static JsonElement Command(MobileEngineSession session, object request) =>
        JsonSerializer.Deserialize<JsonElement>(session.Command(JsonSerializer.SerializeToUtf8Bytes(request)));
}
