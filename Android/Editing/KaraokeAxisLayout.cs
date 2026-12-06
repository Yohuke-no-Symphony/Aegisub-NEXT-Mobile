namespace AegiNext.Mobile.AndroidApp;

internal sealed class KaraokeAxisLayout
{
    internal const int LANE_HEIGHT = 52;
    internal const int PADDING = 24;
    internal readonly Dictionary<string, int> Lanes = [];

    internal KaraokeAxisLayout(double width, IReadOnlyList<KaraokeTimingWord> words, double offset,
        double duration, double zoom, double scroll)
    {
        Width = width;
        Minimum = Math.Min(0, offset);
        Extent = Math.Max(.001, Math.Max(offset + duration, words.Select(word => word.End.Seconds).DefaultIfEmpty(0).Max()) - Minimum);
        Scale = Math.Max(1, width - PADDING * 2) * zoom / Extent;
        Origin = Minimum + Math.Clamp(scroll, 0, Extent);
        var ends = new List<EditingTimestamp>();
        foreach (var word in words.OrderBy(word => word.Start).ThenBy(word => word.End)
                     .ThenBy(word => word.StartIndex).ThenBy(word => word.Id))
        {
            var lane = ends.FindIndex(end => end.CompareTo(word.Start) <= 0);
            if (lane < 0)
            {
                lane = ends.Count;
                ends.Add(word.End);
            }
            else
            {
                ends[lane] = word.End;
            }
            Lanes[word.Id] = lane;
        }
        LaneCount = Math.Max(1, ends.Count);
    }

    internal double Width { get; }
    internal double Minimum { get; }
    internal double Extent { get; }
    internal double Scale { get; }
    internal double Origin { get; }
    internal int LaneCount { get; }

    internal float X(double time) => (float)(PADDING + (time - Origin) * Scale);

    internal (float Left, float Right, float Top, float Bottom) Box(KaraokeTimingWord word, double startShift = 0, double endShift = 0)
    {
        var left = X(word.Start.Seconds + startShift);
        var top = Lanes[word.Id] * LANE_HEIGHT + 4;
        return (left, Math.Max(left + 1, X(word.End.Seconds + endShift)), top, top + LANE_HEIGHT - 8);
    }
}
