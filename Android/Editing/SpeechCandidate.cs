using System.Text.Json.Nodes;
using AegiNext.Core.Timing;
using AegiNext.Speech;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SpeechCandidate
{
    private readonly EditingTimestamp start;
    private readonly EditingTimestamp end;
    private SpeakerTurnPreview? turn;
    private bool validTimes = true;
    private readonly bool canReviewTogether;

    internal SpeechCandidate(JsonObject row, bool speakers, int index)
    {
        Id = Guid.TryParse(row.Text("id"), out var id) && id != Guid.Empty ? id.ToString() : Guid.NewGuid().ToString();
        start = EditingTimestamp.FromSeconds(Math.Max(0, row["start"].Seconds()));
        end = EditingTimestamp.FromSeconds(row["end"].Seconds());
        StartText = start.Display();
        EndText = end.Display();
        Text = row.Text("text");
        Score = row.Number("score");
        if (speakers)
        {
            Name = row.Text("speakerName");
            Color = row.Text("speakerColor");
            Group = row.Text("groupId", row.Text("speakerId"));
            SourceAudioPath = row.Text("isolatedAudioPath");
            canReviewTogether = row.Flag("canReviewTogether", true);
            var speaker = Guid.TryParse(row.Text("speakerId"), out var speakerId) ? speakerId : Guid.Empty;
            turn = new(Guid.Parse(Id), speaker, Time(start), Time(end), Text, row.Flag("isOverlap"),
                row.Text("reviewReason") is { Length: > 0 } reason ? reason : null, SourceAudioPath.Length > 0, index)
            {
                RecognizedSpeakerId = Guid.TryParse(row.Text("recognizedSpeakerId"), out var recognized) ? recognized : null
            };
        }
        Included = !NeedsReview;
    }

    internal string Id { get; }
    internal string StartText
    {
        get;
        set
        {
            field = value;
            UpdateTurnTime();
        }
    }
    internal string EndText
    {
        get;
        set
        {
            field = value;
            UpdateTurnTime();
        }
    }
    internal string Text { get; set; }
    internal bool Included { get; set; }
    internal bool Applied { get; private set; }
    internal string Group { get; } = "";
    internal string Name { get; private set; } = "";
    internal string Color { get; private set; } = "";
    internal string SourceAudioPath { get; } = "";
    internal string AudioPath => turn?.HasTargetAudio == true ? SourceAudioPath : "";
    internal double Score { get; }
    internal Guid? SpeakerId => turn?.SpeakerId;
    internal bool Overlap => turn?.IsOverlap == true;
    internal bool TooShort => validTimes && turn?.IsTooShort == true;
    internal bool NeedsReview => !validTimes || turn?.NeedsReview == true;
    internal bool CanAssignGroup(Guid role) => validTimes && !Applied && canReviewTogether && turn?.CanAssignGroup(role) == true;

    private void UpdateTurnTime()
    {
        if (turn == null)
        {
            return;
        }
        try
        {
            var (begin, finish) = Read(double.MaxValue);
            turn = turn with { Start = Time(begin), End = Time(finish) };
            validTimes = true;
        }
        catch (Exception error) when (error is FormatException or InvalidOperationException or OverflowException or ArgumentOutOfRangeException)
        {
            // A partially entered time must not participate in group review.
            validTimes = false;
        }
    }

    internal void Assign((Guid Id, string Name, string Color) role, bool individual = true)
    {
        if (!validTimes || turn == null || turn.IsTooShort || Applied || role.Id == Guid.Empty)
        {
            throw new InvalidOperationException("请先确认候选角色。");
        }
        turn = turn.Assign(role.Id, individual);
        Name = role.Name;
        Color = role.Color;
        Included = true;
    }

    internal (EditingTimestamp Start, EditingTimestamp End) Read(double limit)
    {
        var begin = start.ParseEdit(StartText);
        var finish = end.ParseEdit(EndText);
        if (begin.Numerator < 0 || finish.CompareTo(begin) <= 0 || finish.Seconds > limit + .000063)
        {
            throw new InvalidOperationException("请检查所选字幕的入点和出点。");
        }
        return (begin, finish);
    }

    internal JsonObject Interval(double limit, bool fill)
    {
        var (begin, finish) = Read(limit);
        var interval = new JsonObject { ["id"] = Id, ["text"] = Text };
        if (fill)
        {
            interval["start"] = begin.Seconds;
            interval["end"] = finish.Seconds;
        }
        else
        {
            interval["start"] = begin.Write();
            interval["end"] = finish.Write();
        }
        if (turn != null)
        {
            var edited = turn with { Start = Time(begin), End = Time(finish) };
            if (!fill && (!edited.CanApply || !turn.CanApply))
            {
                throw new InvalidOperationException("请先确认候选角色。");
            }
            interval["speakerId"] = turn.SpeakerId.ToString();
            interval["speakerName"] = Name;
            interval["speakerColor"] = Color;
        }
        return interval;
    }

    internal void MarkApplied()
    {
        Applied = true;
        Included = false;
    }

    private static MediaTime Time(EditingTimestamp value) => new(value.Numerator, value.Denominator);
}
