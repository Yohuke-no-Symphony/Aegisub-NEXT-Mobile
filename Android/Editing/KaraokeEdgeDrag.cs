using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class KaraokeEdgeDrag
{
    private readonly KaraokeTimingWord word;
    private readonly EditingTimestamp offset;
    private readonly bool start;
    private readonly bool linked;
    private readonly bool snap;
    private readonly double scale;
    private readonly EditingTimestamp? lower;
    private readonly EditingTimestamp? upper;
    private readonly EditingTimestamp[] boundaries;

    internal KaraokeEdgeDrag(KaraokeTimingWord word, IReadOnlyList<KaraokeTimingWord> words, bool start, bool linked,
        bool snap, double scale, EditingTimestamp offset, EditingTimestamp duration)
    {
        this.word = word;
        this.start = start;
        this.linked = linked;
        this.snap = snap;
        this.scale = scale;
        this.offset = offset;
        var length = word.End - word.Start;
        var tick = new EditingTimestamp(1, 10_000_000);
        var minimum = length.CompareTo(tick) < 0 ? length : tick;
        var moving = words.Where(Moves).Select(item => item.Start).ToList();
        if (start)
        {
            moving.Add(word.Start);
            upper = length - minimum;
        }
        lower = moving.Count == 0 ? null : EditingTimestamp.Zero - moving.Min();
        if (!start && (lower == null || lower.Value.CompareTo(minimum - length) < 0))
        {
            lower = minimum - length;
        }
        boundaries = words.Where(item => item.Id != word.Id && !Moves(item))
            .SelectMany(item => new[] { item.Start, item.End })
            .Concat([EditingTimestamp.Zero, offset, offset + duration])
            .Where(time => time.Numerator >= 0).Order().ToArray();
    }

    private bool Moves(KaraokeTimingWord item)
    {
        return linked && (start ? item.StartIndex < word.StartIndex : item.StartIndex > word.StartIndex);
    }

    internal EditingTimestamp Delta(float translation)
    {
        if (translation == 0)
        {
            return EditingTimestamp.Zero;
        }
        var edge = start ? word.Start : word.End;
        var delta = EditingTimestamp.FromSeconds(translation / scale);
        if (snap)
        {
            var centiseconds = (long)Math.Round((edge.Seconds + delta.Seconds) * 100, MidpointRounding.AwayFromZero);
            var align = new EditingTimestamp(centiseconds, 100);
            delta = align - edge;
            var nearest = double.PositiveInfinity;
            foreach (var boundary in boundaries)
            {
                var distance = Math.Abs(boundary.Seconds - align.Seconds) * scale;
                var shift = boundary - edge;
                if (distance <= 8 && distance < nearest && Within(shift))
                {
                    nearest = distance;
                    delta = shift;
                }
            }
        }
        if (lower is { } minimum && delta.CompareTo(minimum) < 0)
        {
            return minimum;
        }
        return upper is { } maximum && delta.CompareTo(maximum) > 0 ? maximum : delta;
    }

    private bool Within(EditingTimestamp time) => (lower == null || time.CompareTo(lower.Value) >= 0)
        && (upper == null || time.CompareTo(upper.Value) <= 0);

    internal (double Start, double End) Adjustment(KaraokeTimingWord candidate, EditingTimestamp delta)
    {
        if (candidate.Id == word.Id)
        {
            return start ? (delta.Seconds, 0) : (0, delta.Seconds);
        }
        return Moves(candidate) ? (delta.Seconds, delta.Seconds) : (0, 0);
    }

    internal JsonObject? Command(EditingTimestamp delta)
    {
        if (delta.Numerator == 0)
        {
            return null;
        }
        return new()
        {
            ["karaokeClipId"] = word.Id,
            [start ? "start" : "end"] = ((start ? word.Start : word.End) + delta - offset).Write(),
            ["linked"] = linked
        };
    }
}
