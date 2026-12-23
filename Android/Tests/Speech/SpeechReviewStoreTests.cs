using System.Text.Json.Nodes;
using System.Text.Json;
using AegiNext.Mobile.Engine;
using Xunit;

namespace AegiNext.Mobile.AndroidApp;

public sealed class SpeechReviewStoreTests
{
    private readonly SpeechReviewStore review = new();
    private readonly JsonObject project = new() { ["id"] = Guid.NewGuid().ToString() };
    private readonly Guid role = Guid.NewGuid();

    public SpeechReviewStoreTests()
    {
        review.Bind(project);
    }

    [Fact]
    public void FillUsesStableIdsAndRetainsTimesAndUntouchedRowsAcrossTabs()
    {
        review.Complete(review.Revision, new() { ["mode"] = "timing" }, [Row(.2), Row(.6)]);
        var initial = review.Items("timing");
        initial[0].StartText = "1/30";
        initial[1].Included = false;
        initial[1].Text = "保留";
        review.Complete(review.Revision, new() { ["mode"] = "transcription" }, [Row(.9)]);
        var intervals = review.Intervals("timing", 2, fill: true);
        Assert.Single(intervals);
        Assert.Equal(1d / 30, intervals[0]!["start"].Seconds(), 6);
        review.Complete(review.Revision, new() { ["mode"] = "fill", ["reviewMode"] = "timing", ["intervals"] = intervals },
            [new JsonObject { ["id"] = initial[0].Id, ["start"] = 1.0, ["end"] = 2.0, ["text"] = "您好" }]);
        Assert.Equal("1/30", initial[0].StartText);
        Assert.Equal("您好", initial[0].Text);
        Assert.Equal("保留", initial[1].Text);
        Assert.Single(review.Items("transcription"));
    }

    [Fact]
    public void LibraryOnlyRefreshPreservesInFlightAndReviewedResults()
    {
        var revision = review.Revision;
        review.Complete(revision, new() { ["mode"] = "timing" }, [Row(.5)]);
        var snapshot = project.DeepClone().AsObject();
        snapshot["stylePresets"] = new JsonArray(new JsonObject { ["name"] = "A" });
        snapshot["effectPresets"] = new JsonArray();
        project.RefreshLibraryPresets(snapshot);
        review.Bind(project);
        Assert.Equal("A", project.Rows("stylePresets").Single().Text("name"));
        Assert.Single(review.Intervals("timing", 1));
        review.Complete(revision, new() { ["mode"] = "transcription" }, [Row(.5)]);
        Assert.True(review.Current("transcription"));
    }

    [Fact]
    public void StaleProjectAndReplacedAudioRejectCompletionAndSubmission()
    {
        var original = review.Revision;
        review.Complete(original, new() { ["mode"] = "timing" }, [Row(.5)]);
        review.Bind(project.DeepClone().AsObject());
        Assert.Throws<InvalidOperationException>(() => review.Intervals("timing", 1));
        Assert.Throws<InvalidOperationException>(() => review.Complete(original, new() { ["mode"] = "timing" }, [Row(.5)]));
        var current = review.Revision;
        review.Reset();
        Assert.Empty(review.Items("timing"));
        Assert.Throws<InvalidOperationException>(() => review.Complete(current, new() { ["mode"] = "timing" }, [Row(.1)]));
    }

    [Fact]
    public void AnonymousGroupsCanBeConfirmedWithoutCreatingLibraryRoles()
    {
        review.Complete(review.Revision, new() { ["mode"] = "speakers" }, [Row(.7), Row(.9)], "Speaker");
        var rows = review.Items("speakers");
        var id = Assert.IsType<Guid>(rows[0].SpeakerId);
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(id, rows[1].SpeakerId);
        Assert.True(rows[0].NeedsReview);
        Assert.Equal("Speaker 1", rows[1].Name);
        Assert.Equal(2, review.AssignGroup(rows[0], (id, rows[0].Name, rows[0].Color)));
        Assert.Equal(2, review.Intervals("speakers", 1).Count);
    }

    [Fact]
    public void RemovingAndReplacingReviewDeletesOnlyOwnedExcerptsEvenAfterReassignment()
    {
        var directory = Directory.CreateTempSubdirectory("aeginext-voices-");
        try
        {
            var row = Row(.7);
            var path = Path.Combine(directory.FullName, row.Text("id") + ".wav");
            var other = Path.Combine(directory.FullName, Guid.NewGuid() + ".wav");
            File.WriteAllBytes(path, []);
            File.WriteAllBytes(other, []);
            row["isolatedAudioPath"] = path;
            var invalid = Row(.9);
            invalid["isolatedAudioPath"] = other;
            var options = new JsonObject { ["mode"] = "speakers" };
            review.Complete(review.Revision, options, [row, invalid]);
            var first = review.Items("speakers")[0];
            first.Assign((Guid.NewGuid(), "说话人", "#AABBCC"));
            Assert.Empty(first.AudioPath);
            review.Complete(review.Revision, options, [Row(.9)]);
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(other));
            var valid = row.DeepClone().AsObject();
            File.WriteAllBytes(path, []);
            review.Complete(review.Revision, options, [valid]);
            review.Reset();
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(other));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void WholeGroupOnlyAssignsEligibleUnreviewedTurns()
    {
        var conflict = Row(.7);
        conflict["recognizedSpeakerId"] = Guid.NewGuid().ToString();
        review.Complete(review.Revision, new() { ["mode"] = "speakers" }, [Row(.149), Row(.499), Row(.5), conflict, Row(.8)]);
        var rows = review.Items("speakers");
        var person = (role, "甲", "#33AAFF");
        Assert.Throws<InvalidOperationException>(() => rows[0].Assign(person));
        rows[4].Assign((Guid.NewGuid(), "乙", "#BB0066"));
        Assert.Equal(1, review.AssignGroup(rows[2], person));
        Assert.True(rows[0].NeedsReview);
        Assert.True(rows[1].NeedsReview);
        Assert.False(rows[2].NeedsReview);
        Assert.True(rows[3].NeedsReview);
        Assert.Equal("乙", rows[4].Name);
        Assert.Equal(2, review.Intervals("speakers", 1).Count);
    }

    [Fact]
    public void GroupReviewUsesEditedTimesAndDoesNotOverrideAnIndividuallyConfirmedTurn()
    {
        review.Complete(review.Revision, new() { ["mode"] = "speakers" }, [Row(.7), Row(.9)]);
        var rows = review.Items("speakers");
        rows[0].EndText = "0.2";
        var other = Guid.NewGuid();
        rows[1].Assign((other, "独白", "#447799"));
        Assert.False(rows[0].CanAssignGroup(role));
        Assert.Equal(0, review.AssignGroup(rows[0], (role, "甲", "#224488")));
        rows[0].EndText = "0.5";
        Assert.Equal(1, review.AssignGroup(rows[0], (role, "甲", "#224488")));
        Assert.Equal(other, rows[1].SpeakerId);
    }

    [Fact]
    public void SuccessfulCommitLocksOnlySubmittedIds()
    {
        review.Complete(review.Revision, new() { ["mode"] = "timing" }, [Row(.5), Row(.9)]);
        var rows = review.Items("timing");
        rows[1].Included = false;
        var submitted = review.Intervals("timing", 2);
        review.Bind(project.DeepClone().AsObject());
        review.MarkApplied("timing", submitted);
        rows[0].Included = true;
        rows[1].Included = true;
        Assert.True(rows[0].Applied);
        Assert.Equal(rows[1].Id, review.Intervals("timing", 2).Single().Text("id"));
    }

    [Fact]
    public void InvalidTimesAreRejectedBeforeSubmit()
    {
        review.Complete(review.Revision, new() { ["mode"] = "timing" }, [Row(.4)]);
        var item = review.Items("timing")[0];
        item.EndText = "1/3";
        item.StartText = "1/2";
        Assert.Throws<InvalidOperationException>(() => review.Intervals("timing", 1));
        item.EndText = "2";
        Assert.Throws<InvalidOperationException>(() => review.Intervals("timing", 1));
    }

    [Theory]
    [InlineData("timing")]
    [InlineData("transcription")]
    [InlineData("speakers")]
    public void ReviewedBatchHasOneUndoBoundaryAndReopensWithCandidateIds(string mode)
    {
        using var engine = new MobileEngineSession();
        var before = JsonNode.Parse(engine.Query("""{"kind":"state"}"""u8))!.AsObject();
        review.Bind(before);
        var first = Row(.8);
        var second = Row(1.9);
        second["start"] = 1d;
        review.Complete(review.Revision, new() { ["mode"] = mode }, [first, second]);
        var rows = review.Items(mode);
        if (mode == "speakers")
        {
            Assert.Equal(2, review.AssignGroup(rows[0], (role, "独白", "#447799")));
        }
        rows[0].Text = "开始";
        rows[1].Text = "结束";
        var intervals = review.Intervals(mode, 2);
        var command = JsonSerializer.SerializeToUtf8Bytes(new
        {
            kind = "applyKoumoriTiming", projectId = before.Text("id"), name = mode, intervals
        });
        var after = JsonNode.Parse(engine.Command(command))!.AsObject();
        review.Bind(after);
        review.MarkApplied(mode, intervals);
        Assert.Empty(review.Intervals(mode, 2));
        Assert.Throws<InvalidOperationException>(() => engine.Command(command));
        var saved = engine.Save();
        var undone = JsonNode.Parse(engine.Command("""{"kind":"undo"}"""u8))!.AsObject();
        review.Bind(undone);
        Assert.False(review.Current(mode));
        Assert.True(JsonNode.DeepEquals(before["tracks"], undone["tracks"]));
        var reopened = JsonNode.Parse(engine.Open(saved))!.AsObject();
        var cues = reopened.Rows("tracks").SelectMany(track => track.Rows("cues")).ToDictionary(cue => cue.Text("id"));
        foreach (var row in rows)
        {
            Assert.Equal(row.Text, cues[row.Id].Text("text"));
            if (mode == "speakers")
            {
                Assert.Equal(role.ToString(), cues[row.Id].Text("speakerId"));
            }
        }
    }

    private static JsonObject Row(double duration) => new()
    {
        ["id"] = Guid.NewGuid().ToString(), ["start"] = 0d, ["end"] = duration, ["groupId"] = "group",
        ["reviewReason"] = "speaker_identity_uncertain"
    };
}
