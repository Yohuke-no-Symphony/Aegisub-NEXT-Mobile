using Android.App;
using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchToolbar(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private string search = "";
    private IReadOnlyList<(string Label, Action Run)> ProjectActions() =>
    [
        ("欢迎使用 AegiNext", () => Host.Perform("welcome")),
        ("新建工程", () => Host.Perform("newProject")),
        ("打开工程", () => Host.Perform("openProject")),
        ("合并工程", () => Host.Perform("mergeProjects")),
        ("导入字幕", () => Host.Perform("importSubtitles")),
        ("打开或重新连接媒体", () => Host.Perform("openMedia")),
        ("选择媒体流", () => Host.Perform("selectStreams")),
        ("重新授权工程", () => Host.Perform("reauthorizeProject")),
        ("授权工程文件夹", () => Host.Perform("authorizeDirectory")),
        ("保存工程", () => Host.Perform("saveProject")),
        ("另存为", () => Host.Perform("saveProjectAs")),
        ("工程素材", screen.ShowAssets),
        ("重做", () => Ui.Command("redo")),
        ("任务中心", Tasks),
        ("设置", screen.Settings.Show)
    ];

    internal View Welcome()
    {
        var page = Ui.Stack();
        page.SetPadding(Ui.Unit(20), Ui.Unit(14), Ui.Unit(20), 0);
        var header = Ui.Stack(true);
        header.AddView(Ui.Label(Ui.L("欢迎使用 AegiNext"), 24, true), WorkbenchUi.Grow(true));
        header.AddView(Ui.Button("设置", screen.Settings.Show, symbol: "⚙"));
        page.AddView(header, -1, Ui.Unit(56));
        var filter = new EditText(Ui.Activity) { Hint = Ui.L("搜索工程"), Text = search };
        filter.SetSingleLine(true);
        page.AddView(filter);
        var actions = Ui.Stack();
        actions.AddView(Row("新建工程", () => Host.Perform("newProject")));
        actions.AddView(Row("打开工程", () => Host.Perform("openProject")));
        if (Host.State.Flag("hasRecovery"))
        {
            actions.AddView(Row("恢复未保存的工程", () => Host.Perform("recoverProject")));
        }
        page.AddView(actions);
        page.AddView(Ui.Label(Ui.L("最近工程"), 17, true));
        var recents = Ui.Stack();
        void Update()
        {
            recents.RemoveAllViews();
            var entries = Host.State.Rows("recentProjects").Where(row =>
                (row.Text("name") + row.Text("uri")).Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            if (entries.Length == 0)
            {
                recents.AddView(Ui.Label(Ui.L(search.Length == 0 ? "还没有最近打开的工程" : "没有匹配的工程")));
            }
            foreach (var entry in entries)
            {
                var options = new JsonObject { ["uri"] = entry.Text("uri") };
                var name = entry.Text("name", entry.Text("uri"));
                var button = Row(name, () => Host.Perform("openRecent", options));
                button.LongClick += (_, _) => Ui.Choose(name, [("从列表移除", () => Host.Perform("removeRecent", options))]);
                recents.AddView(button);
            }
        }
        filter.TextChanged += (_, _) =>
        {
            search = filter.Text ?? "";
            Update();
        };
        Update();
        page.AddView(Ui.Scroll(recents), WorkbenchUi.Grow());
        page.FocusableInTouchMode = true;
        page.RequestFocus();
        return page;
    }

    private TextView Row(string label, Action action)
    {
        var button = Ui.Button(label, action);
        button.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        button.SetMinimumHeight(Ui.Unit(44));
        return button;
    }

    internal View Header(bool compact)
    {
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetBackgroundColor(Ui.Panel);
        var project = Ui.Stack(true);
        project.ContentDescription = Ui.L("工程");
        project.SetGravity(GravityFlags.CenterVertical);
        project.SetPadding(Ui.Unit(6), 0, 0, 0);
        var mark = Ui.Label("▤", 21, true);
        mark.Gravity = GravityFlags.Center;
        mark.SetTextColor(Ui.Accent);
        mark.Background = Ui.Background(Ui.Inset, false);
        project.AddView(mark, Ui.Unit(35), Ui.Unit(35));
        var caption = Ui.Stack();
        caption.SetGravity(GravityFlags.CenterVertical);
        var title = Ui.Label(Host.State.Text("name", "AegiNext"), 16, true);
        title.SetSingleLine();
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        caption.AddView(title);
        var status = Ui.Label(Ui.L("AegiNext 工程"), 11);
        status.SetTextColor(Ui.Secondary);
        caption.AddView(status);
        project.AddView(caption, WorkbenchUi.Grow(true));
        project.Focusable = true;
        project.Click += (_, _) => Ui.Choose("工程", ProjectActions());
        row.AddView(project, WorkbenchUi.Grow(true));
        var count = Host.Tasks.OfType<JsonObject>().Count(task => task.Text("state") is "preparing" or "queued" or "running" or "cancelling");
        row.AddView(Ui.Button("任务中心", Tasks, symbol: "☷ " + count));
        var undo = Ui.Button("撤销", () => Ui.Command("undo"), symbol: "↶");
        undo.Enabled = Host.State.Flag("canUndo");
        undo.Alpha = undo.Enabled ? 1f : 0.4f;
        row.AddView(undo);
        if (!compact)
        {
            var redo = Ui.Button("重做", () => Ui.Command("redo"), symbol: "↷");
            redo.Enabled = Host.State.Flag("canRedo");
            redo.Alpha = redo.Enabled ? 1f : 0.4f;
            row.AddView(redo);
            row.AddView(Ui.Button("布局", screen.Layouts));
        }
        row.AddView(Ui.Button("导出", () => Export(false), true, compact ? "⇧" : null));
        return row;
    }

    internal View More()
    {
        var items = Ui.Stack();
        foreach (var action in ProjectActions())
        {
            items.AddView(Row(action.Label, action.Run));
        }
        items.AddView(Row("字幕和视频压制", () => Export(false)));
        return Ui.Scroll(items);
    }

    internal View Preview()
    {
        var column = Ui.Stack();
        column.AddView(screen.PreviewAnchor(), WorkbenchUi.Grow());
        var controls = Ui.Stack(true);
        controls.SetGravity(GravityFlags.CenterVertical);
        controls.SetBackgroundColor(Ui.Inset);
        var clock = Ui.Label(WorkbenchData.Clock(Host.PositionSeconds), 11);
        controls.AddView(clock, WorkbenchUi.Grow(true));
        controls.AddView(Ui.Button("上一帧", () => Host.Perform("stepFrame", new() { ["frames"] = -1 }), symbol: "◀"));
        TextView? toggle = null;
        toggle = Ui.Button("播放／暂停", () =>
        {
            Host.TogglePlayback();
            toggle!.Text = Host.IsPlaying ? "Ⅱ" : "▶";
        }, symbol: Host.IsPlaying ? "Ⅱ" : "▶");
        toggle.Background = Ui.Background(Ui.Panel, false);
        toggle.SetTextColor(Ui.Accent);
        toggle.LongClick += (_, _) => Ui.Choose("试听", [
            ("试听当前字幕", () => Audition(44)), ("试听入点前", () => Audition(41)), ("试听出点后", () => Audition(42)),
            ("试听字幕开头", () => Audition(43)), ("试听字幕结尾", () => Audition(64))
        ]);
        controls.AddView(toggle);
        controls.AddView(Ui.Button("下一帧", () => Host.Perform("stepFrame", new() { ["frames"] = 1 }), symbol: "▸"));
        void Tick()
        {
            if (!clock.IsAttachedToWindow)
            {
                return;
            }
            var time = WorkbenchData.Clock(Host.PositionSeconds);
            var icon = Host.IsPlaying ? "Ⅱ" : "▶";
            if (clock.Text != time)
            {
                clock.Text = time;
            }
            if (toggle.Text != icon)
            {
                toggle.Text = icon;
            }
            clock.PostDelayed(Tick, Host.IsPlaying ? 100 : 400);
        }
        clock.ViewAttachedToWindow += (_, _) => Tick();
        var quality = (int)Host.Settings.Number("PreviewQuality", 0);
        var heights = new[] { 540, 720, 1080, 320 };
        var height = heights[Math.Clamp(quality, 0, 3)];
        controls.AddView(new View(Ui.Activity), WorkbenchUi.Grow(true));
        controls.AddView(Ui.Button("预览质量", () => Ui.Choose("预览质量", new[] { 3, 0, 1, 2 }.Select(value =>
            (heights[value] + "p", (Action)(() => Host.Perform("setSetting", new() { ["key"] = "PreviewQuality", ["value"] = value }))))),
            symbol: height + "p⌄"));
        column.AddView(controls, -1, Ui.Unit(39));
        return column;
    }

    private void Export(bool video)
    {
        var body = Ui.Stack();
        body.SetPadding(Ui.Unit(12), 0, Ui.Unit(12), 0);
        var formats = new[] { "ASS", "SRT", "LRC", Ui.L("增强 LRC"), "MP4 · H.264 / AAC" };
        var mode = Spinner(formats, video ? 4 : 0);
        body.AddView(mode);
        var tracks = Host.State.Rows("tracks").ToArray();
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(v => v!.ToString()).ToHashSet();
        body.AddView(Ui.Label(Ui.L("轨道"), 15, true));
        var checks = tracks.Select(track =>
        {
            var check = new CheckBox(Ui.Activity) { Text = track.Text("name"), Checked = visible?.Contains(track.Text("id")) ?? true };
            body.AddView(check);
            return check;
        }).ToArray();
        var presets = (Host.Settings["exportPresets"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
        var picker = Spinner(new[] { Ui.L("默认") }.Concat(presets.Select(r => r.Text("name"))).ToArray(), 0);
        body.AddView(picker);
        void Update() => picker.Visibility = mode.SelectedItemPosition == 4 ? ViewStates.Visible : ViewStates.Gone;
        mode.ItemSelected += (_, _) => Update();
        Update();
        var dialog = new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L("导出"))!.SetView(Ui.Scroll(body))!
            .SetNegativeButton(Ui.L("取消"), (_, _) =>
            {
            })!.SetPositiveButton(Ui.L("导出"), (_, _) =>
            {
            })!.Show()!;
        dialog.GetButton((int)Android.Content.DialogButtonType.Positive)!.Click += (_, _) => Ui.Run(() =>
        {
            var ids = tracks.Where((_, index) => checks[index].Checked).Select(t => t.Text("id")).ToArray();
            var options = new JsonObject { ["ids"] = WorkbenchData.List(ids) };
            if (mode.SelectedItemPosition == 4)
            {
                if (picker.SelectedItemPosition > 0)
                {
                    options["videoPreset"] = presets[picker.SelectedItemPosition - 1].DeepClone();
                }
                Host.Perform("exportVideo", options);
            }
            else
            {
                options["format"] = new[] { "ass", "srt", "lrc", "enhancedLrc" }[mode.SelectedItemPosition];
                Host.Perform("exportSubtitles", options);
            }
            dialog.Dismiss();
        });
    }

    private Spinner Spinner(string[] titles, int selected)
    {
        var spinner = new Spinner(Ui.Activity);
        var adapter = new ArrayAdapter<string>(Ui.Activity, Android.Resource.Layout.SimpleSpinnerDropDownItem, titles);
        spinner.Adapter = adapter;
        spinner.SetSelection(selected);
        return spinner;
    }

    private void Tasks()
    {
        var list = Ui.Stack();
        list.SetPadding(Ui.Unit(10), 0, Ui.Unit(10), 0);
        var dialog = new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L("任务中心"))!.SetView(Ui.Scroll(list))!
            .SetNegativeButton(Ui.L("关闭"), (_, _) =>
            {
            })!.Create()!;
        void Update() => Ui.Activity.RunOnUiThread(() =>
        {
            if (!dialog.IsShowing)
            {
                return;
            }
            list.RemoveAllViews();
            if (Host.Tasks.Count == 0)
            {
                list.AddView(Ui.Label(Ui.L("暂无任务")));
            }
            foreach (var task in Host.Tasks.OfType<JsonObject>())
            {
                var state = task.Text("state").ToLowerInvariant();
                var active = state is "queued" or "running" or "preparing" or "cancelling";
                var group = Ui.Stack();
                var head = Ui.Stack(true);
                head.AddView(Ui.Label(task.Text("title"), 16, true), WorkbenchUi.Grow(true));
                var status = Ui.Label(Ui.L(state switch
                {
                    "queued" => "排队中",
                    "preparing" => "准备中",
                    "running" => "运行中",
                    "cancelling" => "正在取消",
                    "completed" => "已完成",
                    "cancelled" => "已取消",
                    "interrupted" => "已中断",
                    "needsmedia" => "需要媒体",
                    "failed" => "失败",
                    _ => state
                }), 12, true);
                status.SetTextColor(state == "failed" ? Android.Graphics.Color.OrangeRed : Ui.Accent);
                head.AddView(status);
                group.AddView(head);
                var progress = new ProgressBar(Ui.Activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
                {
                    Max = 1000,
                    Progress = (int)Math.Clamp(task.Number("progress") * 1000, 0, 1000)
                };
                group.AddView(progress);
                if (task["message"]?.ToString() is { Length: > 0 } message)
                {
                    group.AddView(Ui.Label(message, 12));
                }
                var actions = Ui.Stack(true);
                var id = task.Text("id");
                void Add(string label, string action) => actions.AddView(Ui.Button(label, () => Host.Perform(action, new() { ["id"] = id })));
                if (active)
                {
                    Add("取消", "taskCancel");
                }
                else
                {
                    if (state == "completed" && task.Text("kind").Contains("video", StringComparison.OrdinalIgnoreCase))
                    {
                        Add("保存视频", "taskSave");
                    }
                    if (state is "interrupted" or "needsmedia" or "cancelled" or "failed")
                    {
                        Add("重试", "taskRetry");
                        if (state == "needsmedia")
                        {
                            Add("重新关联媒体", "taskRelink");
                        }
                    }
                    var swipe = 0f;
                    group.Touch += (_, e) =>
                    {
                        var ev = e.Event!;
                        if (ev.ActionMasked == MotionEventActions.Down)
                        {
                            swipe = ev.GetX();
                        }
                        if (ev.ActionMasked == MotionEventActions.Up && swipe - ev.GetX() > Ui.Unit(48))
                        {
                            Ui.Choose("任务中心", [("删除", () => Host.Perform("taskDelete", new() { ["id"] = id }))]);
                        }
                        e.Handled = true;
                    };
                    Add("删除", "taskDelete");
                }
                group.AddView(actions);
                list.AddView(group);
            }
        });
        dialog.DismissEvent += (_, _) => Host.Changed -= Update;
        Host.Changed += Update;
        dialog.Show();
        Update();
    }

    private void Audition(int command)
    {
        if (screen.Cue is not { } cue)
        {
            return;
        }
        var start = cue["start"].Seconds();
        var end = cue["end"].Seconds();
        var span = Host.Settings.Number("SubtitleAuditionMilliseconds", 500) / 1000;
        (start, end) = command switch
        {
            41 => (Math.Max(0, start - span), start),
            42 => (end, end + span),
            43 => (start, Math.Min(end, start + span)),
            64 => (Math.Max(start, end - span), end),
            _ => (start, end)
        };
        Host.Perform("audition", new()
        {
            ["start"] = start,
            ["end"] = end
        });
    }

    internal bool Key(KeyEvent key)
    {
        if (Ui.Activity.CurrentFocus is EditText || key.KeyCode == Keycode.Back)
        {
            return false;
        }
        var command = screen.Settings.KeyCommand(key);
        if (command == null)
        {
            return false;
        }
        Ui.Run(() =>
        {
            var action = command switch
            {
                0 => "newProject",
                1 => "openProject",
                2 => "saveProject",
                3 => "saveProjectAs",
                4 => "openMedia",
                5 => "importSubtitles",
                48 => "mergeProjects",
                _ => null
            };
            if (action != null)
            {
                Host.Perform(action);
                return;
            }
            switch (command)
            {
                case 6:
                    Export(false);
                    break;
                case 7:
                    Ui.Command("undo");
                    break;
                case 8:
                    Ui.Command("redo");
                    break;
                case 9:
                    screen.Settings.Show();
                    break;
                case 10:
                    Host.TogglePlayback();
                    break;
                case 11:
                    Host.Seek(Math.Max(0, Host.PositionSeconds - 5));
                    break;
                case 12:
                    Host.Seek(Host.PositionSeconds + 5);
                    break;
                case 19:
                    Export(true);
                    break;
                case 34 when screen.Cue != null:
                    screen.EditCue(screen.Cue);
                    break;
                case 41 or 42 or 43 or 44 or 64:
                    Audition(command.Value);
                    break;
                case 49 or 50 when screen.Clip != null:
                    Host.Seek(screen.Clip[command == 49 ? "start" : "end"].Seconds());
                    break;
                case 65 or 66:
                    Host.Perform("stepFrame", new()
                    {
                        ["frames"] = command == 65 ? -1 : 1
                    });
                    break;
                default:
                    screen.EditingShortcut(command.Value);
                    break;
            }
        });
        return true;
    }
}
