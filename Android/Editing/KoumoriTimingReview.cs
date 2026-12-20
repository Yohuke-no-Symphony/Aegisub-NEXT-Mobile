using System.Globalization;
using System.Text.Json.Nodes;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class KoumoriTimingReview(WorkbenchScreen screen, Action<JsonObject> select)
{
    private IWorkbenchHost Host => screen.Host;
    private WorkbenchUi Ui => screen.Ui;

    internal void Show()
    {
        var form = new WorkbenchForm(Ui, "Koumori 自动打轴", "koumori_review");
        var project = Host.State.Text("id");
        var originalMedia = Host.State["media"]?.DeepClone();
        var controls = new List<(CheckBox Included, EditText Start, EditText End, EditingTimestamp InitialStart, EditingTimestamp InitialEnd)>();
        JsonObject? reviewedState = null;
        string? reviewedJob = null;
        string? viewState = null;
        ProgressBar? progress = null;
        var apply = Ui.Button("采纳所选", Apply);
        apply.Id = Resource.Id.koumori_apply;
        form.Header.AddView(apply, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));

        void Update()
        {
            if (Host.State.Text("id") != project || !JsonNode.DeepEquals(originalMedia, Host.State["media"]))
            {
                form.Dismiss();
                return;
            }
            var job = Host.Query(new() { ["kind"] = "timingAnalysis" });
            var state = job.Text("state");
            var jobId = job.Text("id");
            var hasAudio = Host.State.Flag("canAuditionSubtitle");
            var key = $"{state}/{jobId}/{hasAudio}";
            if (key == viewState)
            {
                if (progress != null)
                {
                    progress.Progress = (int)Math.Round(job.Number("progress") * 100);
                }
                return;
            }
            viewState = key;
            form.Rows.RemoveAllViews();
            controls.Clear();
            progress = null;
            var body = form.Section();
            if (state is "running" or "preparing" or "queued")
            {
                form.AddRow(body, Ui.Label(Ui.L("正在分析所选音轨")));
                progress = new ProgressBar(Ui.Activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
                {
                    Progress = (int)Math.Round(job.Number("progress") * 100),
                    Max = 100
                };
                body.AddView(progress, -1, Ui.Unit(20));
                form.AddRow(body, form.ActionRow("取消分析", () => Host.Perform("taskCancel", new() { ["id"] = jobId })));
            }
            else if (state != "completed")
            {
                if (job["message"] != null)
                {
                    form.AddRow(body, Ui.Label(job.Text("message")));
                }
                var button = form.ActionRow("分析所选音轨", () => Host.Perform("analyzeTiming"));
                button.Enabled = hasAudio;
                button.Alpha = button.Enabled ? 1 : .45f;
                form.AddRow(body, button);
            }
            else
            {
                reviewedJob = jobId;
                reviewedState = Host.State;
                foreach (var (candidate, index) in Host.State.Rows("timingCandidates").Select((item, index) => (item, index)))
                {
                    var start = ReadTime(candidate["start"]);
                    var end = ReadTime(candidate["end"]);
                    if (start.Numerator < 0)
                    {
                        start = EditingTimestamp.Zero;
                    }
                    if (end.CompareTo(start) <= 0)
                    {
                        continue;
                    }
                    var box = Ui.Stack();
                    box.SetPadding(Ui.Unit(8), Ui.Unit(3), Ui.Unit(8), Ui.Unit(6));
                    var heading = Ui.Stack(true);
                    var included = new CheckBox(Ui.Activity)
                    {
                        Text = string.Format(CultureInfo.CurrentCulture, Ui.L("候选 %lld · %@")
                            .Replace("%lld", "{0}", StringComparison.Ordinal).Replace("%@", "{1}", StringComparison.Ordinal),
                            index + 1, candidate.Number("score").ToString("P0", CultureInfo.CurrentCulture)),
                        Checked = true
                    };
                    included.SetTextColor(Ui.Foreground);
                    included.CheckedChange += (_, _) => RefreshApply();
                    heading.AddView(included, WorkbenchUi.Grow(true));
                    var startField = TimeField("入点", start);
                    var endField = TimeField("出点", end);
                    heading.AddView(Ui.Button("试听", () =>
                    {
                        var begin = Edited(startField, start);
                        var finish = Edited(endField, end);
                        EnsureInterval(begin, finish);
                        Host.Perform("audition", new() { ["start"] = begin.Seconds, ["end"] = finish.Seconds });
                    }, symbol: "▶"));
                    box.AddView(heading, -1, Ui.Unit(43));
                    var limits = Ui.Stack(true);
                    limits.AddView(startField, WorkbenchUi.Grow(true));
                    limits.AddView(Ui.Label("→"));
                    limits.AddView(endField, WorkbenchUi.Grow(true));
                    box.AddView(limits, -1, Ui.Unit(42));
                    controls.Add((included, startField, endField, start, end));
                    form.AddRow(body, box);
                }
                if (controls.Count == 0)
                {
                    form.AddRow(body, Ui.Label(Ui.L("这条音轨没有可用的字幕区间。")));
                    var retry = form.ActionRow("分析所选音轨", () => Host.Perform("analyzeTiming"));
                    retry.Enabled = hasAudio;
                    form.AddRow(body, retry);
                }
                else
                {
                    var toggle = form.ActionRow("取消全选", () =>
                    {
                        var next = controls.Any(row => !row.Included.Checked);
                        foreach (var row in controls)
                        {
                            row.Included.Checked = next;
                        }
                    });
                    foreach (var row in controls)
                    {
                        row.Included.CheckedChange += (_, _) => toggle.Text = Ui.L(controls.All(item => item.Included.Checked) ? "取消全选" : "全选");
                    }
                    body.AddView(toggle, 0, new LinearLayout.LayoutParams(-1, Ui.Unit(44)));
                }
            }
            RefreshApply();
        }

        void RefreshApply()
        {
            apply.Enabled = controls.Any(row => row.Included.Checked);
            apply.Alpha = apply.Enabled ? 1 : .45f;
        }

        void Apply()
        {
            var latest = Host.Query(new() { ["kind"] = "timingAnalysis" });
            if (reviewedState == null || !ReferenceEquals(reviewedState, Host.State) || latest.Text("id") != reviewedJob)
            {
                throw new InvalidOperationException("工程或音轨已变化，请重新打开打轴预览。");
            }
            var intervals = new JsonArray();
            foreach (var row in controls.Where(row => row.Included.Checked))
            {
                var start = Edited(row.Start, row.InitialStart);
                var end = Edited(row.End, row.InitialEnd);
                EnsureInterval(start, end);
                intervals.Add(new JsonObject { ["start"] = start.Write(), ["end"] = end.Write() });
            }
            var tracks = Host.State.Rows("tracks").Select(track => track.Text("id")).ToHashSet();
            Ui.Command("applyKoumoriTiming", new() { ["projectId"] = project, ["name"] = "Koumori", ["intervals"] = intervals });
            var added = Host.State.Rows("tracks").FirstOrDefault(track => !tracks.Contains(track.Text("id")))?.Rows("cues").FirstOrDefault();
            if (added != null)
            {
                select(added);
            }
            form.Dismiss();
        }

        void Schedule() => form.Rows.Post(() =>
        {
            if (form.Rows.IsAttachedToWindow)
            {
                Update();
            }
        });
        Host.Changed += Schedule;
        Host.TasksChanged += Schedule;
        form.Closed += () =>
        {
            Host.Changed -= Schedule;
            Host.TasksChanged -= Schedule;
        };
        Update();
        form.Show();
    }

    private void EnsureInterval(EditingTimestamp start, EditingTimestamp end)
    {
        var origin = Host.State["media"]?["playbackOrigin"];
        var limit = Host.State.Number("mediaDuration", Host.DurationSeconds) - origin.Seconds();
        if (start.Numerator < 0 || end.CompareTo(start) <= 0 || end.Seconds > limit + .000063)
        {
            throw new InvalidOperationException("请检查所选字幕的入点和出点。");
        }
    }

    private static EditingTimestamp ReadTime(JsonNode? node) => node is JsonObject ? EditingTimestamp.From(node) : EditingTimestamp.FromSeconds(node.Seconds());

    private static EditingTimestamp Edited(EditText field, EditingTimestamp existing)
        => field.Text == existing.Display() ? existing : EditingTimestamp.Parse(field.Text ?? "");

    private EditText TimeField(string title, EditingTimestamp time)
    {
        var field = new EditText(Ui.Activity)
        {
            Text = time.Display(),
            TextSize = 14,
            Typeface = Android.Graphics.Typeface.Monospace,
            ContentDescription = Ui.L(title)
        };
        field.SetSingleLine(true);
        return field;
    }
}
