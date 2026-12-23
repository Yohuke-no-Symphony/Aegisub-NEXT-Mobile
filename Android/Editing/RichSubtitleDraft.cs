using System.Text.Json.Nodes;
using AegiNext.Core.Editing;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class RichSubtitleDraft
{
    private readonly JsonArray edits = [];
    private string? baseText;
    internal JsonObject? Projection { get; private set; }
    internal string? Text => Projection?["text"]?.GetValue<string>();
    internal JsonObject InsertionStyle { get; } = new();
    internal (int Start, int Length) Selection { get; private set; }

    internal void Select((int Start, int Length) selection)
    {
        if (selection != Selection)
        {
            InsertionStyle.Clear();
            Selection = selection;
        }
    }

    internal void Change(IWorkbenchHost host, JsonObject cue, string value, int start, int length, bool inline = false)
    {
        var old = Text ?? cue.Text("text");
        if (old == value)
        {
            return;
        }
        var delta = value.Length - old.Length;
        var boundaries = SubtitleTextEditMap.Boundaries(old);
        if (length + delta < 0 || !boundaries.Contains(start) || !boundaries.Contains(start + length) ||
            !value.AsSpan(0, start).SequenceEqual(old.AsSpan(0, start)) ||
            !value.AsSpan(start + length + delta).SequenceEqual(old.AsSpan(start + length)))
        {
            // Some input methods replace an entire composition or part of a grapheme on commit.
            var map = SubtitleTextEditMap.Between(old, value);
            start = map.OriginalStart;
            length = map.OriginalEnd - start;
        }
        var replacement = value.Substring(start, length + delta);
        baseText ??= cue.Text("text");
        var edit = new JsonObject { ["startIndex"] = start, ["length"] = length, ["text"] = replacement };
        if (!inline && length == 0 && InsertionStyle.Count != 0)
        {
            edit["insertionStyle"] = InsertionStyle.DeepClone();
        }
        edits.Add(edit);
        try
        {
            var request = new JsonObject { ["kind"] = "previewSubtitleDraft", ["id"] = cue.Text("id"), ["text"] = value };
            Attach(request);
            Projection = host.Query(request);
        }
        catch
        {
            edits.RemoveAt(edits.Count - 1);
            throw;
        }
        if (inline)
        {
            InsertionStyle.Clear();
        }
        Selection = (start + replacement.Length, 0);
        if (value == cue.Text("text") && JsonNode.DeepEquals(Projection, cue))
        {
            Clear();
        }
    }

    internal void Attach(JsonObject request)
    {
        if (edits.Count != 0)
        {
            request["baseText"] = baseText;
            request["textEdits"] = edits.DeepClone();
        }
    }

    internal void Clear()
    {
        baseText = null;
        edits.Clear();
        Projection = null;
    }
}
