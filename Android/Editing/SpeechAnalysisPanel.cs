using System.Text.Json.Nodes;
using Android.Views;
using Android.Widget;
using AegiNext.Speech;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SpeechAnalysisPanel(WorkbenchScreen screen)
{
    private static readonly (string Key, string Label)[] modes =
        [("timing", "自动打轴"), ("speakers", "多人声"), ("transcription", "转写")];
    private static readonly (string Key, string Label)[] languages =
        [("auto", "自动检测"), ("zh", "中文"), ("en", "英语"), ("ja", "日语"), ("ko", "韩语")];
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private SpeechReviewStore Review => Host.SpeechReview;
    private string Mode => Review.Mode;
    private double Limit => Host.State.Number("mediaDuration", Host.DurationSeconds) - (Host.State["media"]?["playbackOrigin"].Seconds() ?? 0);
    private bool busy;

    internal View Build()
    {
        var body = Ui.Identify(Ui.Stack(), "workbench_speechAnalysis");
        body.ImportantForAccessibility = ImportantForAccessibility.Yes;
        var header = Ui.Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        var tabs = Ui.Identify(Ui.Stack(true), "speechAnalysis_mode");
        foreach (var mode in modes)
        {
            var selected = mode.Key == Mode;
            var tab = Ui.Identify(Ui.Button(mode.Label, () =>
            {
                Review.Mode = mode.Key;
                screen.RequestRender();
            }, selected), "speechAnalysis_" + mode.Key);
            tab.Selected = selected;
            tab.SetSingleLine();
            if (selected)
            {
                tab.Background = Ui.Background(Ui.Inset, 8);
            }
            tabs.AddView(tab);
        }
        header.AddView(Ui.Strip(tabs), WorkbenchUi.Grow(true));
        header.AddView(Ui.Identify(Ui.IconButton("设置", "settings", screen.Settings.ShowSpeech, Ui.Accent),
            "speechAnalysis_settings"), Ui.Unit(44), -1);
        body.AddView(header, -1, Ui.Unit(44));

        var job = Host.Query(new() { ["kind"] = "timingAnalysis" });
        busy = job.Text("state") is "queued" or "preparing" or "running" or "cancelling";
        var canRun = !busy && Host.State.Flag("canAuditionSubtitle");
        var rows = Review.Visible(Mode).ToArray();
        var total = Review.Items(Mode).Length;
        var current = Review.Current(Mode);
        var tools = Ui.Stack(true);
        var start = Ui.Identify(Ui.Button(busy ? "取消分析" : "分析所选音轨", () =>
        {
            if (busy)
            {
                Host.Perform("taskCancel", new() { ["id"] = job.Text("id") });
                return;
            }
            screen.EnsureSpeechDraftsCommitted();
            if (Mode == "timing")
            {
                Host.Perform("analyzeTiming");
                return;
            }
            var args = new JsonObject { ["mode"] = Mode, ["language"] = Review.Language };
            if (Mode == "speakers" && Review.Target.HasValue)
            {
                args["speakerId"] = Review.Target.ToString();
            }
            if (Review.SelectionOnly)
            {
                if (Host.TimelineSelection is not { } span)
                {
                    throw new InvalidOperationException("请选择时间线选区。");
                }
                args["start"] = span.Start;
                args["end"] = span.End;
            }
            Host.Perform("analyzeSpeech", args);
        }, true), "speechAnalysis_analyze");
        Enabled(start, busy || canRun && (Mode != "timing" || Host.Settings["Koumori"].Flag("Enabled", true)));
        tools.AddView(start);
        if (Mode != "timing")
        {
            tools.AddView(Ui.Button(Review.SelectionOnly ? "时间线选区" : "整轨", anchor =>
                Ui.Menu(anchor, new WorkbenchMenuItem[] {
                    new("整轨", () => Scope(false), !Review.SelectionOnly),
                    new("时间线选区", Host.TimelineSelection.HasValue ? () => Scope(true) : null, Review.SelectionOnly)
                })));
        }
        if (Mode == "speakers")
        {
            var target = Ui.Button(Review.Target.HasValue ? "指定角色" : "全部角色",
                anchor => Ui.Menu(anchor, Targets()));
            if (Review.Target.HasValue)
            {
                var selected = Host.ListVoices().FirstOrDefault(item => item.Id == Review.Target);
                target.Text = selected.Name ?? Ui.L("指定角色");
            }
            tools.AddView(target);
        }
        var language = Ui.Button("转写语言", anchor => Ui.Menu(anchor, Languages()));
        language.Text = Ui.L(languages.FirstOrDefault(item => item.Key == Review.Language).Label ?? Review.Language);
        tools.AddView(language);
        if (Mode == "speakers" && total > 0)
        {
            tools.AddView(Ui.Button("筛选", anchor => Ui.Menu(anchor, Filters()), Review.Filter.HasValue));
            tools.AddView(Ui.Button("显示在时间线", () =>
            {
                Review.ShowOnTimeline = !Review.ShowOnTimeline;
                screen.RequestRender();
            }, Review.ShowOnTimeline));
        }
        body.AddView(Ui.Strip(tools), -1, Ui.Unit(42));
        body.AddView(Ui.Separator(), -1, 1);
        if (busy)
        {
            var bar = new ProgressBar(Ui.Activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max = 1000, ContentDescription = Ui.L("正在分析")
            };
            void Update() => bar.Progress = (int)Math.Clamp(Host.Query(new() { ["kind"] = "timingAnalysis" }).Number("progress") * 1000, 0, 1000);
            body.ViewAttachedToWindow += (_, _) => Host.TasksChanged += Update;
            body.ViewDetachedFromWindow += (_, _) => Host.TasksChanged -= Update;
            Update();
            body.AddView(bar, -1, Ui.Unit(8));
        }
        else if (job.Text("state") == "failed" && job.Text("message") is { Length: > 0 } message)
        {
            var error = Ui.Label(Ui.L(message));
            error.SetTextColor(WorkbenchDesign.Color("warning", Ui.Dark));
            body.AddView(error);
        }
        if (total > 0 && !current)
        {
            body.AddView(Ui.Label(Ui.L("语音分析结果已过期，请重新分析。")));
        }
        var candidates = Ui.Identify(new ListView(Ui.Activity)
        {
            DividerHeight = 1, ItemsCanFocus = true,
            DescendantFocusability = DescendantFocusability.AfterDescendants
        }, "speechAnalysis_candidates");
        var actions = Ui.Stack(true);
        var toggle = Ui.Button("全选", () =>
        {
            var next = rows.Any(row => !row.Included && !row.Applied && !row.TooShort);
            foreach (var item in rows)
            {
                item.Included = next && !item.Applied && !item.TooShort;
            }
            screen.RequestRender();
        });
        actions.AddView(toggle);
        var apply = Ui.Identify(Ui.Button(Mode == "speakers" ? "按角色生成字幕" : "添加到新轨道", () =>
        {
            screen.EnsureSpeechDraftsCommitted();
            var generated = rows.FirstOrDefault(row => row.Included && !row.Applied)?.Id;
            var result = Ui.Command("applySpeechReview", new()
            {
                ["mode"] = Mode, ["projectId"] = Host.State.Text("id"), ["revision"] = Review.Revision
            });
            if (generated != null && result.Rows("sceneTracks").SelectMany(track => track.Rows("clips"))
                .FirstOrDefault(clip => clip.Text("subtitleId") == generated) is { } added)
            {
                screen.Select(added);
            }
        }, true), "speechAnalysis_apply");
        var fill = Ui.Identify(Ui.Button("转写所选", () =>
        {
            screen.EnsureSpeechDraftsCommitted();
            Host.Perform("analyzeSpeech", new()
            {
                ["mode"] = "fill", ["language"] = Review.Language, ["reviewMode"] = Mode,
                ["intervals"] = Review.Intervals(Mode, Limit, fill: true)
            });
        }), "speechAnalysis_fill");
        if (Mode != "transcription")
        {
            actions.AddView(fill);
        }
        actions.AddView(apply);
        var clear = Ui.Identify(Ui.Button("清除结果", () => Ui.Confirm("清除结果",
            () => Host.Perform("clearSpeech", new() { ["mode"] = Mode }))), "speechAnalysis_clear");
        clear.SetTextColor(WorkbenchDesign.Color("destructive", Ui.Dark));
        Enabled(clear, !busy);
        actions.AddView(clear);

        void RefreshActions()
        {
            var any = rows.Any(row => row.Included && !row.Applied);
            Enabled(toggle, current && !busy && rows.Any(row => !row.Applied && !row.TooShort));
            toggle.Text = Ui.L(rows.Any(row => !row.Included && !row.Applied && !row.TooShort) ? "全选" : "取消全选");
            Enabled(fill, canRun && current && any);
            Enabled(apply, canRun && current && any && !rows.Any(row => row.Included && row.NeedsReview));
        }

        if (rows.Length > 0)
        {
            candidates.Adapter = new SpeechCandidateAdapter(rows, row => Candidate(row, RefreshActions));
            body.AddView(candidates, WorkbenchUi.Grow());
            var focus = Array.FindIndex(rows, value => value.Id == Review.Focused);
            if (focus >= 0)
            {
                candidates.SetSelection(focus);
            }
        }
        else
        {
            var empty = Ui.Label(Ui.L(!Host.State.Flag("canAuditionSubtitle") ? "请先选择含音频的媒体。" :
                busy ? "正在分析" : current ? "这条音轨没有可用的字幕区间。" : "分析所选音轨"));
            empty.Gravity = GravityFlags.Center;
            empty.SetTextColor(Ui.Secondary);
            body.AddView(empty, WorkbenchUi.Grow());
        }
        if (total > 0)
        {
            RefreshActions();
            body.AddView(Ui.Strip(actions), -1, Ui.Unit(44));
        }
        return body;
    }

    private View Candidate(SpeechCandidate row, Action refresh)
    {
        var container = Ui.Stack();
        container.SetPadding(Ui.Unit(6), 0, Ui.Unit(6), Ui.Unit(5));
        var editable = Review.Current(Mode) && !busy && !row.Applied;
        var line = Ui.Stack(true);
        var name = Mode == "speakers" ? row.Name : Mode == "timing" ? row.Score.ToString("P0") : "Whisper";
        var label = row.Overlap ? $"{name} · {Ui.L("重叠发言")}" : name;
        var check = new CheckBox(Ui.Activity) { Checked = row.Included };
        void RefreshStatus()
        {
            var status = row.Applied ? "已生成" : row.TooShort ? "片段过短" : row.NeedsReview ? "待复核" : "已确认";
            check.Text = Mode == "speakers" || row.Applied ? $"{label} · {Ui.L(status)}" : label;
            check.Enabled = editable && !row.TooShort;
        }
        RefreshStatus();
        check.SetTextColor(row.Color.Length > 0 ? WorkbenchUi.FromCss(row.Color, Ui.Dark ? "#EEF1F5" : "#192630") : Ui.Foreground);
        check.SetSingleLine(true);
        check.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        check.CheckedChange += (_, _) =>
        {
            row.Included = check.Checked;
            refresh();
        };
        line.AddView(check, WorkbenchUi.Grow(true));
        var locate = Ui.IconButton("定位到片段起点", "location.viewfinder", () =>
        {
            var (start, end) = row.Read(Limit);
            screen.FocusSpeech(row.Id, start.Seconds, end.Seconds);
        }, Ui.Accent);
        line.AddView(locate, Ui.Unit(42), -1);
        line.AddView(Ui.IconButton("试听", "play", () =>
        {
            var (start, end) = row.Read(Limit);
            screen.FocusSpeech(row.Id, start.Seconds, end.Seconds);
            Host.Perform("audition", new() { ["start"] = start.Seconds, ["end"] = end.Seconds });
        }, Ui.Accent), Ui.Unit(42), -1);
        if (Mode == "speakers")
        {
            var more = Ui.IconButton("确认角色", "more", anchor => Ui.Menu(anchor, SpeakerActions(row)), Ui.Foreground);
            Enabled(more, !busy && Review.Current(Mode));
            line.AddView(more, Ui.Unit(42), -1);
        }
        container.AddView(line, -1, Ui.Unit(40));
        var timing = Ui.Stack(true);
        timing.AddView(Field("入点", row.StartText, value => row.StartText = value, time: true), WorkbenchUi.Grow(true));
        timing.AddView(Ui.Label("→"));
        timing.AddView(Field("出点", row.EndText, value => row.EndText = value, time: true), WorkbenchUi.Grow(true));
        container.AddView(timing, -1, Ui.Unit(42));
        container.AddView(Field("编辑字幕正文", row.Text, value => row.Text = value));
        return container;

        EditText Field(string title, string text, Action<string> changed, bool time = false)
        {
            var field = new EditText(Ui.Activity)
            {
                Text = text, TextSize = 14, Enabled = editable, ContentDescription = Ui.L(title), Hint = Ui.L(title)
            };
            field.SetTextColor(Ui.Foreground);
            field.SetHintTextColor(Ui.Secondary);
            if (time)
            {
                field.SetSingleLine();
                field.Typeface = Android.Graphics.Typeface.Monospace;
                field.FocusChange += (_, e) =>
                {
                    if (!e.HasFocus && field.IsAttachedToWindow)
                    {
                        screen.RefreshSpeechTimeline();
                    }
                };
            }
            field.TextChanged += (_, _) =>
            {
                changed(field.Text ?? "");
                if (time && Mode == "speakers")
                {
                    RefreshStatus();
                    if (row.TooShort)
                    {
                        check.Checked = false;
                    }
                    refresh();
                }
            };
            return field;
        }
    }

    private IEnumerable<WorkbenchMenuItem> SpeakerActions(SpeechCandidate row)
    {
        var voices = Host.ListVoices();
        var people = Host.State.Rows("speakers")
            .Select(person => (Id: Guid.Parse(person.Text("id")), Name: person.Text("name"), Color: person.Text("color")))
            .Concat(voices).Concat(Review.Items("speakers")
                .Where(item => item.SpeakerId.HasValue && item.SpeakerId != Guid.Empty)
                .Select(item => (Id: item.SpeakerId!.Value, Name: item.Name, Color: item.Color)))
            .DistinctBy(item => item.Id).ToArray();
        if (!row.Applied && !row.TooShort)
        {
            yield return new("单独确认", Children: () => Options(false));
            yield return new("整组确认", Children: row.Group.Length > 0 ? () => Options(true) : null);
        }
        yield return new("试听分离人声", row.AudioPath.Length > 0 ?
            () => Host.Perform("auditionIsolated", new() { ["id"] = row.Id }) : null, Icon: "play");
        if (!row.Overlap)
        {
            yield return new("登记声样", Children: () => voices.Count > 0 ?
                voices.Select(voice => new WorkbenchMenuItem(voice.Name, () =>
                {
                    var (start, end) = row.Read(Limit);
                    Host.RegisterVoiceTurn(voice.Id, (long)Math.Round(start.Seconds * 1e6), (long)Math.Round(end.Seconds * 1e6));
                }, row.SpeakerId == voice.Id)) : [new("请先登记角色。")]);
        }

        IEnumerable<WorkbenchMenuItem> Options(bool group)
        {
            if (people.Length == 0)
            {
                yield return new("请先登记角色。");
            }
            foreach (var person in people)
            {
                yield return new(person.Name, group && !row.CanAssignGroup(person.Id) ? null : () =>
                {
                    if (group)
                    {
                        if (Review.AssignGroup(row, person) == 0)
                        {
                            throw new InvalidOperationException("没有可用于整组确认的候选。");
                        }
                    }
                    else
                    {
                        row.Assign(person);
                    }
                    Review.Filter = null;
                    Review.Focused = row.Id;
                    screen.RequestRender();
                }, row.SpeakerId == person.Id);
            }
        }
    }

    private IEnumerable<WorkbenchMenuItem> Languages()
    {
        foreach (var language in languages)
        {
            yield return new(language.Label, () => SetLanguage(language.Key), language.Key == Review.Language);
        }
        yield return new("其他", () => Ui.Prompt("转写语言", Review.Language, SetLanguage));

        void SetLanguage(string value)
        {
            var key = value.Trim().ToLowerInvariant();
            if (!TranscriptionRequest.IsValidLanguage(key))
            {
                throw new FormatException(Ui.L("转写语言"));
            }
            Review.Language = key;
            screen.RequestRender();
        }
    }

    private IEnumerable<WorkbenchMenuItem> Targets()
    {
        yield return new("全部角色", () => Choose(null), Review.Target == null);
        foreach (var voice in Host.ListVoices())
        {
            yield return new(voice.Name, () => Choose(voice.Id), Review.Target == voice.Id);
        }
        void Choose(Guid? id)
        {
            Review.Target = id;
            screen.RequestRender();
        }
    }

    private IEnumerable<WorkbenchMenuItem> Filters()
    {
        yield return new("全部角色", () => Choose(null), Review.Filter == null);
        foreach (var row in Review.Items("speakers").DistinctBy(item => item.SpeakerId))
        {
            yield return new(row.Name, () => Choose(row.SpeakerId), Review.Filter == row.SpeakerId);
        }
        void Choose(Guid? id)
        {
            Review.Filter = id;
            screen.RequestRender();
        }
    }

    private void Scope(bool enabled)
    {
        Review.SelectionOnly = enabled;
        screen.RequestRender();
    }

    private static void Enabled(View button, bool enabled)
    {
        button.Enabled = enabled;
        button.Alpha = enabled ? 1 : WorkbenchDesign.Metric("toolbarButtonDisabledOpacity");
    }
}
