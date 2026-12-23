using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SpeechReviewStore
{
    private readonly Dictionary<string, (long Revision, SpeechCandidate[] Items)> results = [];
    private JsonObject? project;

    internal long Revision { get; private set; }
    internal string Mode { get; set; } = "timing";
    internal string Language { get; set; } = "auto";
    internal bool SelectionOnly { get; set; }
    internal Guid? Target { get; set; }
    internal Guid? Filter { get; set; }
    internal bool ShowOnTimeline { get; set; } = true;
    internal string? Focused { get; set; }
    internal bool Current(string mode) => results.TryGetValue(mode, out var value) && value.Revision == Revision;
    internal SpeechCandidate[] Items(string mode) => results.TryGetValue(mode, out var value) ? value.Items : [];
    internal IEnumerable<SpeechCandidate> Visible(string mode) =>
        mode == "speakers" && Filter.HasValue ? Items(mode).Where(row => row.SpeakerId == Filter) : Items(mode);

    internal void Bind(JsonObject state)
    {
        if (!ReferenceEquals(project, state))
        {
            project = state;
            Revision++;
        }
    }

    internal void Reset()
    {
        Revision++;
        Clear("speakers");
        results.Clear();
        Target = null;
        SelectionOnly = false;
    }

    internal void Clear(string mode)
    {
        if (mode == "speakers")
        {
            foreach (var row in Items(mode))
            {
                DeleteExcerpt(row.Id, row.SourceAudioPath);
            }
            Filter = null;
            Focused = null;
        }
        results.Remove(mode);
    }

    internal static void DiscardExcerpts(IEnumerable<JsonObject> rows)
    {
        foreach (var row in rows)
        {
            DeleteExcerpt(row.Text("id"), row.Text("isolatedAudioPath"));
        }
    }

    private static void DeleteExcerpt(string id, string path)
    {
        if (!Guid.TryParse(id, out var token) || !Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetFileName(path), token + ".wav", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            var directory = Directory.GetParent(path);
            if (directory == null || directory.Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetTempPath()) ||
                !directory.Name.StartsWith("aeginext-voices-", StringComparison.Ordinal) || directory.LinkTarget != null)
            {
                return;
            }
            File.Delete(path);
            if (!directory.EnumerateFileSystemInfos().Any())
            {
                directory.Delete();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A cache eviction or active player may race cleanup.
        }
    }

    internal void Complete(long version, JsonObject options, JsonArray rows, string speakerLabel = "说话人")
    {
        if (version != Revision)
        {
            throw Stale();
        }
        var mode = options.Text("mode");
        if (mode == "fill")
        {
            var source = options.Text("reviewMode");
            if (!Current(source))
            {
                throw Stale();
            }
            var originals = Items(source).ToDictionary(row => row.Id, StringComparer.OrdinalIgnoreCase);
            var requests = options.Rows("intervals").ToDictionary(row => row.Text("id"), StringComparer.OrdinalIgnoreCase);
            var updates = new List<(SpeechCandidate Row, string Text)>();
            foreach (var row in rows.OfType<JsonObject>())
            {
                var id = row.Text("id");
                if (!originals.TryGetValue(id, out var original) || !requests.Remove(id, out var request) ||
                    original.Applied || original.Text != request.Text("text"))
                {
                    throw Stale();
                }
                var (start, end) = original.Read(double.MaxValue);
                if (start.Seconds != request["start"].Seconds() || end.Seconds != request["end"].Seconds())
                {
                    throw Stale();
                }
                updates.Add((original, row.Text("text")));
            }
            if (requests.Count != 0)
            {
                throw Stale();
            }
            foreach (var update in updates)
            {
                update.Row.Text = update.Text;
            }
            return;
        }
        var groups = new Dictionary<string, (Guid Id, string Name)>();
        var accepted = new List<SpeechCandidate>();
        foreach (var row in rows.OfType<JsonObject>())
        {
            if (row["end"].Seconds() <= Math.Max(0, row["start"].Seconds()))
            {
                DeleteExcerpt(row.Text("id"), row.Text("isolatedAudioPath"));
                continue;
            }
            var source = row;
            if (mode == "speakers" && (!Guid.TryParse(row.Text("speakerId"), out var id) || id == Guid.Empty))
            {
                var group = row.Text("groupId", row.Text("id"));
                if (!groups.TryGetValue(group, out var identity))
                {
                    identity = (Guid.TryParse(group, out var token) && token != Guid.Empty ? token : Guid.NewGuid(),
                        $"{speakerLabel} {groups.Count + 1}");
                    groups[group] = identity;
                }
                source = row.DeepClone().AsObject();
                source["speakerId"] = identity.Id.ToString();
                source["speakerName"] = identity.Name;
                source["speakerColor"] = "#648ACB";
                source["reviewReason"] ??= "speaker_identity_uncertain";
            }
            accepted.Add(new(source, mode == "speakers", accepted.Count));
        }
        Clear(mode);
        results[mode] = (Revision, accepted.ToArray());
    }

    internal int AssignGroup(SpeechCandidate group, (Guid Id, string Name, string Color) role)
    {
        if (!Current("speakers") || group.Group.Length == 0)
        {
            return 0;
        }
        var count = 0;
        foreach (var row in Items("speakers").Where(row => row.Group == group.Group && row.CanAssignGroup(role.Id)))
        {
            if (row.SpeakerId == role.Id && !row.NeedsReview)
            {
                continue;
            }
            row.Assign(role, individual: false);
            count++;
        }
        return count;
    }

    internal JsonArray Intervals(string mode, double limit, bool fill = false)
    {
        if (!Current(mode))
        {
            throw Stale();
        }
        return new JsonArray(Visible(mode).Where(row => row.Included && !row.Applied)
            .Select(row => (JsonNode?)row.Interval(limit, fill)).ToArray());
    }

    internal void MarkApplied(string mode, JsonArray intervals)
    {
        var ids = intervals.Select(row => row.Text("id")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = Items(mode);
        foreach (var item in items.Where(row => ids.Contains(row.Id)))
        {
            item.MarkApplied();
        }
        results[mode] = (Revision, items);
    }

    private static InvalidOperationException Stale() => new("语音分析结果已过期，请重新分析。");
}
