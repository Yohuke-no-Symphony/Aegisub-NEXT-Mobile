using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed record KaraokeTimingWord(string Id, int StartIndex, int Length, EditingTimestamp Start,
    EditingTimestamp End, string ColorHex, string HighlightKind)
{
    internal int EndIndex => StartIndex + Length;

    internal static KaraokeTimingWord Read(JsonObject value) => new(value.Text("id"), (int)value.Number("startIndex"),
        (int)value.Number("length"), EditingTimestamp.From(value["start"]), EditingTimestamp.From(value["end"]),
        value.Text("colorHex"), value.Text("highlightKind"));

    internal string Text(string draft)
    {
        return StartIndex >= 0 && Length > 0 && StartIndex < draft.Length && Length <= draft.Length - StartIndex
            ? draft.Substring(StartIndex, Length) : "";
    }
}
