using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using System.Globalization;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchToolbar
{
    private static readonly (int Value, int Height, string Title)[] previewQualities =
    [
        (3, 320, "低清 · 320p"),
        (0, 540, "流畅 · 540p"),
        (1, 720, "标准 · 720p"),
        (2, 1080, "高清 · 1080p")
    ];
    private string search = "";
    private Action? refreshWelcome;

    internal View Welcome(bool landscapePhone)
    {
        var page = Ui.Stack();
        var canvas = WorkbenchDesign.Color("formCanvas", Ui.Dark);
        var card = WorkbenchDesign.Color("formCard", Ui.Dark);
        var caption = WorkbenchDesign.Color("formLabel", Ui.Dark);
        page.SetBackgroundColor(canvas);
        var horizontalInset = Ui.Unit(WorkbenchDesign.Metric(landscapePhone
            ? "welcomeLandscapePhoneHorizontalInset" : "welcomeHorizontalInset"));
        page.SetPadding(horizontalInset, 0, horizontalInset, 0);
        var top = new FrameLayout(Ui.Activity);
        var settings = Ui.Identify(Ui.IconButton("设置", "settings", screen.Settings.Show, Ui.Accent), "workbench_settings");
        settings.Background = Ui.Background(card, 22);
        top.AddView(settings, new FrameLayout.LayoutParams(Ui.Unit(44), Ui.Unit(44), GravityFlags.End | GravityFlags.CenterVertical));
        var title = Ui.Identify(Ui.Label(Ui.L("欢迎使用 AegiNext"), landscapePhone ? 17 : 34, true), "welcome_title");
        title.SetPadding(0, 0, 0, 0);
        title.SetTextColor(WorkbenchDesign.Color("formForeground", Ui.Dark));
        title.SetIncludeFontPadding(false);
        title.SetSingleLine();
        title.Ellipsize = TextUtils.TruncateAt.End;
        var titleHeight = Ui.Unit(53 * Math.Max(1, Ui.Activity.Resources!.Configuration!.FontScale));
        if (landscapePhone)
        {
            title.Gravity = GravityFlags.Center;
            top.AddView(title, new FrameLayout.LayoutParams(-1, -1, GravityFlags.Center)
            {
                LeftMargin = Ui.Unit(52),
                RightMargin = Ui.Unit(52)
            });
        }
        page.AddView(top, -1, Ui.Unit(WorkbenchDesign.Metric(landscapePhone
            ? "welcomeLandscapePhoneHeaderHeight" : "welcomeHeaderHeight")));
        if (!landscapePhone)
        {
            page.AddView(title, -1, titleHeight);
        }

        var searchRow = Ui.Identify(Ui.Stack(true), "welcome_search_container");
        searchRow.ImportantForAccessibility = ImportantForAccessibility.Yes;
        searchRow.SetGravity(GravityFlags.CenterVertical);
        searchRow.SetPadding(Ui.Unit(17), 0, Ui.Unit(16), 0);
        searchRow.Background = Ui.Background(Color.ParseColor(Ui.Dark ? "#202024" : "#FBFBFF"), 24);
        searchRow.Elevation = Ui.Unit(3);
        searchRow.AddView(Ui.Icon("search", caption, 22), Ui.Unit(23), -1);
        var filter = Ui.Identify(new EditText(Ui.Activity)
        {
            Text = search,
            Hint = Ui.L("搜索工程"),
            TextSize = 17,
            InputType = InputTypes.ClassText,
            ImeOptions = global::Android.Views.InputMethods.ImeAction.Search
        }, "welcome_search");
        filter.SetSingleLine();
        filter.SetPadding(Ui.Unit(7), 0, 0, 0);
        filter.SetTextColor(Ui.Foreground);
        filter.SetHintTextColor(caption);
        filter.SetBackgroundColor(Color.Transparent);
        searchRow.AddView(filter, WorkbenchUi.Grow(true));

        var body = Ui.Stack();
        body.SetPadding(0, landscapePhone
            ? Ui.Unit(WorkbenchDesign.Metric("welcomeLandscapePhoneContentTop"))
            : Ui.Unit(3), 0, Ui.Unit(20));
        var label = Ui.Label(Ui.L("最近工程"), 17, true);
        label.SetTextColor(caption);
        label.SetPadding(Ui.Unit(20), Ui.Unit(27), 0, Ui.Unit(10));
        var recentRows = Group(card, 26);
        var actions = Group(card, 26);
        body.AddView(actions, -1, -2);
        body.AddView(label, -1, -2);
        body.AddView(recentRows, -1, -2);
        var list = Ui.Scroll(body);
        page.AddView(list, WorkbenchUi.Grow());
        page.AddView(searchRow, new LinearLayout.LayoutParams(-1, Ui.Unit(48))
        {
            Gravity = GravityFlags.CenterHorizontal,
            LeftMargin = Ui.Unit(8),
            RightMargin = Ui.Unit(8),
            TopMargin = Ui.Unit(8),
            BottomMargin = Ui.Unit(4)
        });
        if (landscapePhone)
        {
            void UpdateListInset()
            {
                if (list.Height == 0 || recentRows.GetChildAt(0) is not { Height: > 0 } firstRecent)
                {
                    return;
                }
                var maximum = Ui.Unit(WorkbenchDesign.Metric("welcomeLandscapePhoneContentTop"));
                var inset = Math.Clamp(list.Height - actions.Height - label.Height - firstRecent.Height, 0, maximum);
                if (body.PaddingTop != inset)
                {
                    body.SetPadding(0, inset, 0, body.PaddingBottom);
                }
            }
            list.LayoutChange += (_, _) => UpdateListInset();
            recentRows.LayoutChange += (_, _) => UpdateListInset();
            page.LayoutChange += (_, args) =>
            {
                var available = args.Right - args.Left - page.PaddingLeft - page.PaddingRight - Ui.Unit(16);
                if (available > 0 && searchRow.LayoutParameters is LinearLayout.LayoutParams layout)
                {
                    var width = Math.Min(available, Ui.Unit(WorkbenchDesign.Metric("welcomeLandscapePhoneSearchWidth")));
                    if (layout.Width != width)
                    {
                        layout.Width = width;
                        searchRow.LayoutParameters = layout;
                    }
                }
            };
        }

        void FilterRecents()
        {
            recentRows.RemoveAllViews();
            var recents = Host.State.Rows("recentProjects").ToArray();
            var query = search.Trim();
            var matching = recents.Where(entry => (entry.Text("name") + " " + RecentDirectory(entry))
                .Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            if (matching.Length == 0)
            {
                var empty = Ui.Label(Ui.L(recents.Length == 0 ? "还没有最近打开的工程" : "没有匹配的工程"), 17);
                empty.SetTextColor(caption);
                empty.SetPadding(Ui.Unit(20), 0, Ui.Unit(20), 0);
                AddWelcomeRow(recentRows, empty);
                return;
            }
            foreach (var entry in matching)
            {
                var uri = entry.Text("uri");
                var name = System.IO.Path.GetFileNameWithoutExtension(entry.Text("name", uri));
                var open = Ui.Identify(WelcomeRow(name, "document", () => Host.Perform("openRecent", new() { ["uri"] = uri }),
                    RecentDirectory(entry)), "welcome_recent");
                open.SetBackgroundColor(card);
                var remove = Ui.Identify(Ui.Button("从列表移除", () => Host.Perform("removeRecent", new() { ["uri"] = uri })), "welcome_remove");
                remove.SetTextColor(Color.White);
                remove.SetBackgroundColor(Color.ParseColor(Ui.Dark ? "#B73638" : "#CB2930"));
                AddWelcomeRow(recentRows, new WorkbenchSwipeRow(Ui, open, remove));
            }
        }

        bool? hasRecovery = null;
        string? recentsSnapshot = null;
        refreshWelcome = () =>
        {
            var canRecover = Host.State.Flag("hasRecovery");
            if (hasRecovery != canRecover)
            {
                hasRecovery = canRecover;
                actions.RemoveAllViews();
                AddWelcomeRow(actions, Ui.Identify(WelcomeRow("新建工程", "create", () => Host.Perform("newProject")), "welcome_new"));
                AddWelcomeRow(actions, Ui.Identify(WelcomeRow("打开工程", "folder", () => Host.Perform("openProject")), "welcome_open"));
                if (canRecover)
                {
                    AddWelcomeRow(actions, Ui.Identify(WelcomeRow("恢复未保存的工程", "undo", () => Host.Perform("recoverProject")), "welcome_recover"));
                }
                AddWelcomeRow(actions, Ui.Identify(WelcomeRow("资源库", "styles", OpenEffectLibrary), "welcome_library"));
            }
            var recentJson = Host.State["recentProjects"]?.ToJsonString() ?? "";
            if (recentsSnapshot != recentJson)
            {
                recentsSnapshot = recentJson;
                FilterRecents();
            }
        };
        filter.TextChanged += (_, _) =>
        {
            search = filter.Text ?? "";
            FilterRecents();
        };
        page.FocusableInTouchMode = true;
        page.RequestFocus();
        return page;
    }

    internal void RefreshWelcome()
    {
        refreshWelcome?.Invoke();
    }

    internal void CloseWelcome()
    {
        if (refreshWelcome is not null)
        {
            refreshWelcome = null;
            search = "";
        }
    }

    private static string RecentDirectory(System.Text.Json.Nodes.JsonObject entry)
    {
        var uri = global::Android.Net.Uri.Parse(entry.Text("uri"));
        return entry.Text("directoryName", System.IO.Path.GetDirectoryName(uri?.LastPathSegment) ?? uri?.Authority ?? "");
    }

    private LinearLayout Group(Color? background = null, float radius = 13)
    {
        var group = Ui.Stack();
        group.Background = Ui.Background(background ?? Ui.Panel, radius);
        group.ClipToOutline = true;
        return group;
    }

    private void AddWelcomeRow(LinearLayout group, View view)
    {
        if (group.ChildCount > 0 && group.GetChildAt(group.ChildCount - 1) is FrameLayout previous)
        {
            var divider = new View(Ui.Activity);
            divider.SetBackgroundColor(WorkbenchDesign.Color("formSeparator", Ui.Dark));
            previous.AddView(divider, new FrameLayout.LayoutParams(-1, Ui.Unit(1), GravityFlags.Bottom)
            {
                LeftMargin = Ui.Unit(60),
                RightMargin = Ui.Unit(20)
            });
        }
        var item = new FrameLayout(Ui.Activity);
        item.AddView(view, -1, -1);
        var rowHeight = Ui.Unit(WorkbenchDesign.Metric("formRowHeight") * Math.Max(1, Ui.Activity.Resources!.Configuration!.FontScale));
        group.AddView(item, -1, rowHeight);
    }

    private LinearLayout WelcomeRow(string label, string icon, Action action, string? path = null)
    {
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Ui.Unit(18), 0, Ui.Unit(20), 0);
        row.Focusable = true;
        var title = path is null ? Ui.L(label) : label;
        row.ContentDescription = title;
        row.Click += (_, _) => Ui.Run(action);
        row.AddView(Ui.Icon(icon, Ui.Accent, 28), Ui.Unit(28), Ui.Unit(28));
        var words = Ui.Stack();
        words.SetPadding(Ui.Unit(14), 0, 0, 0);
        words.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        var caption = Ui.Label(title, 17, path is not null);
        caption.SetPadding(0, 0, 0, 0);
        caption.SetSingleLine();
        caption.Ellipsize = TextUtils.TruncateAt.End;
        caption.SetTextColor(path is null ? Ui.Accent : Ui.Foreground);
        words.AddView(caption, -1, -2);
        if (path is not null)
        {
            var subheading = Ui.Label(path, 12);
            subheading.SetPadding(0, Ui.Unit(2), 0, 0);
            subheading.SetSingleLine();
            subheading.Ellipsize = TextUtils.TruncateAt.Start;
            subheading.SetTextColor(Ui.Secondary);
            words.AddView(subheading, -1, -2);
        }
        row.AddView(words, new LinearLayout.LayoutParams(0, -2, 1));
        return row;
    }

    private void AddGroupedRow(LinearLayout group, View view)
    {
        if (group.ChildCount > 0)
        {
            group.AddView(Ui.Separator(), new LinearLayout.LayoutParams(-1, Ui.Unit(1)) { LeftMargin = Ui.Unit(45) });
        }
        group.AddView(view, -1, -2);
    }

    internal LinearLayout ActionRow(string label, string icon, Action action, string? detail = null, bool verbatim = false)
    {
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Ui.Unit(12), Ui.Unit(8), Ui.Unit(12), Ui.Unit(8));
        row.SetMinimumHeight(Ui.Unit(detail is null ? 44 : 54));
        row.Focusable = true;
        row.Click += (_, _) => Ui.Run(action);
        var title = verbatim ? label : Ui.L(label);
        row.ContentDescription = title;
        row.AddView(Ui.Icon(icon, Ui.Accent), Ui.Unit(23), Ui.Unit(23));
        var words = Ui.Stack();
        words.SetPadding(Ui.Unit(11), 0, 0, 0);
        words.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        var caption = Ui.Label(title, 16, detail is not null);
        caption.SetPadding(0, 0, 0, 0);
        caption.SetSingleLine();
        caption.Ellipsize = TextUtils.TruncateAt.End;
        words.AddView(caption, -1, -2);
        if (detail is not null)
        {
            var subheading = Ui.Label(detail, 12);
            subheading.SetPadding(0, Ui.Unit(2), 0, 0);
            subheading.SetSingleLine();
            subheading.Ellipsize = TextUtils.TruncateAt.Start;
            subheading.SetTextColor(Ui.Secondary);
            words.AddView(subheading, -1, -2);
        }
        row.AddView(words, new LinearLayout.LayoutParams(0, -2, 1));
        return row;
    }

    private void ProjectMenu(View anchor)
    {
        var actions = new List<(string Label, string Icon, Action Run)>
        {
            ("返回欢迎页", "home", () => Host.Perform("welcome")),
            ("新建工程", "create", () => Host.Perform("newProject")),
            ("打开工程", "folder", () => Host.Perform("openProject")),
            ("合并工程", "assets", () => Host.Perform("mergeProjects")),
            ("导入字幕", "subtitles", () => Host.Perform("importSubtitles")),
            Host.State.Flag("mediaAttached") || Host.State["media"] is not null
                ? ("重新连接媒体", "relink", () => Host.Perform("openMedia"))
                : ("打开媒体", "preview", () => Host.Perform("openMedia"))
        };
        if (Host.State.Flag("canSelectMediaStreams"))
        {
            actions.Add(("选择媒体流", "timeline", () => Host.Perform("selectStreams")));
        }
        if (Host.State.Flag("projectAccessNeedsRenewal"))
        {
            actions.Add(("重新授权工程", "document", () => Host.Perform("reauthorizeProject")));
        }
        if (Host.State.Flag("projectFileAttached"))
        {
            actions.Add(("授权工程文件夹", "folder", () => Host.Perform("authorizeDirectory")));
        }
        Menu(anchor, actions,
            [
                ("保存", "save", () => Host.Perform("saveProject")),
                ("另存为", "document", () => Host.Perform("saveProjectAs"))
            ],
            [
                ("设置", "settings", screen.Settings.Show),
                ("资源库", "styles", OpenEffectLibrary),
                ("任务中心", "tasks", Tasks)
            ]);
    }

    private void Menu(View anchor, params IReadOnlyList<(string Label, string Icon, Action Run)>[] sections)
    {
        var menu = Ui.Stack();
        menu.Background = Ui.Background(Ui.Panel, 13);
        menu.ClipToOutline = true;
        var menuHeight = sections.Sum(section => section.Count * 44) + sections.Length - 1;
        var bounds = new Rect();
        anchor.GetWindowVisibleDisplayFrame(bounds);
        var scrollingMenu = Ui.Identify(Ui.Scroll(menu), "workbench_popup_menu");
        var popup = new PopupWindow(scrollingMenu,
            Math.Max(1, Math.Min(Ui.Unit(260), bounds.Width() - Ui.Unit(20))),
            Math.Max(1, Math.Min(Ui.Unit(menuHeight), bounds.Height() - Ui.Unit(70))), true)
        {
            OutsideTouchable = true,
            Elevation = Ui.Unit(12)
        };
        popup.SetBackgroundDrawable(Ui.Background(Ui.Panel, 13));
        foreach (var section in sections)
        {
            if (menu.ChildCount > 0)
            {
                menu.AddView(Ui.Separator(), -1, Ui.Unit(1));
            }
            foreach (var (label, icon, run) in section)
            {
                var button = ActionRow(label, icon, () =>
                {
                    popup.Dismiss();
                    run();
                });
                var id = label switch
                {
                    "返回欢迎页" => "workbench_welcome",
                    "导入字幕" => "workbench_import_subtitles",
                    "合并工程" => "workbench_merge",
                    "设置" => "workbench_settings",
                    "资源库" => "workbench_library",
                    "任务中心" => "workbench_tasks",
                    _ => null
                };
                if (id is not null)
                {
                    Ui.Identify(button, id);
                }
                menu.AddView(button, -1, -2);
            }
        }
        popup.ShowAsDropDown(anchor);
    }

    internal View Header(bool compact)
    {
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetBackgroundColor(Ui.Panel);
        row.SetMinimumHeight(Ui.Unit(WorkbenchDesign.Metric("headerMinimumHeight")));
        var inset = Ui.Unit(WorkbenchDesign.Metric(compact ? "compactHorizontalInset" : "regularHorizontalInset"));
        row.SetPadding(inset, 0, inset, 0);
        var gap = Ui.Unit(compact ? 8 : 12);

        var project = Ui.Identify(Ui.Stack(true), "workbench_project");
        project.ContentDescription = Ui.L("工程");
        project.SetGravity(GravityFlags.CenterVertical);
        project.SetMinimumHeight(Ui.Unit(37));
        var mark = Ui.Icon("project", Ui.Accent, 18);
        mark.Background = Ui.Background(WorkbenchUi.WithOpacity(Ui.Accent, 0.10f), 8);
        project.AddView(mark, Ui.Unit(36), Ui.Unit(35));
        var caption = Ui.Stack();
        caption.SetGravity(GravityFlags.CenterVertical);
        caption.SetPadding(Ui.Unit(8), 0, 0, 0);
        caption.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        var projectName = Host.State.Text("projectDisplayName", Host.State.Text("name"));
        var title = Ui.Label(projectName is "" or "Untitled" ? Ui.L("无标题工程") : projectName, 17, true);
        if (title.Text?.Any(char.IsAsciiLetter) == true)
        {
            title.LetterSpacing = compact ? 0.014f : 0.022f;
        }
        title.SetTextColor(Ui.Accent);
        title.SetPadding(0, 0, 0, 0);
        title.SetSingleLine();
        title.Ellipsize = TextUtils.TruncateAt.End;
        caption.AddView(title, -2, -2);
        var status = Ui.Label(ProjectStatus(), 12);
        status.SetPadding(0, 0, 0, 0);
        status.SetSingleLine();
        status.Ellipsize = TextUtils.TruncateAt.End;
        status.SetTextColor(WorkbenchUi.WithOpacity(Ui.Accent, 0.52f));
        title.SetIncludeFontPadding(false);
        status.SetIncludeFontPadding(false);
        title.FallbackLineSpacing = false;
        status.FallbackLineSpacing = false;
        caption.AddView(status, new LinearLayout.LayoutParams(-2, -2) { TopMargin = Ui.Unit(2) });
        project.AddView(caption, -2, -2);
        project.Focusable = true;
        project.Click += (_, _) => ProjectMenu(project);
        var projectSlot = new FrameLayout(Ui.Activity);
        projectSlot.AddView(project, new FrameLayout.LayoutParams(-2, -2, GravityFlags.CenterVertical | GravityFlags.Start));
        row.AddView(projectSlot, new LinearLayout.LayoutParams(0, -2, 1) { RightMargin = gap + Ui.Unit(4) });

        var count = Host.Tasks.OfType<System.Text.Json.Nodes.JsonObject>()
            .Count(task => task.Text("state") is "preparing" or "queued" or "running" or "cancelling");
        var tasks = Ui.Identify(HeaderButton("任务中心", "tasks", Tasks, count.ToString(CultureInfo.InvariantCulture)), "workbench_tasks_active");
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            tasks.StateDescription = count.ToString(CultureInfo.CurrentCulture);
        }
        AddControl(tasks);
        var undo = Ui.IconButton("撤销", "undo", () => Ui.Command("undo"), Ui.Accent);
        undo.Enabled = Host.State.Flag("canUndo");
        undo.Alpha = undo.Enabled ? 1f : 0.4f;
        AddControl(undo, Ui.Unit(28));
        if (!compact)
        {
            var redo = Ui.IconButton("重做", "redo", () => Ui.Command("redo"), Ui.Accent);
            redo.Enabled = Host.State.Flag("canRedo");
            redo.Alpha = redo.Enabled ? 1f : 0.4f;
            AddControl(redo, Ui.Unit(28));
            var layouts = Ui.Identify(HeaderButton("布局", "layouts", screen.Layouts, Ui.L("布局")), "workbench_layouts");
            layouts.SetMinimumWidth(Ui.Unit(WorkbenchDesign.Metric("regularLayoutWidth")));
            layouts.Background = Ui.Background(WorkbenchUi.WithOpacity(Ui.Accent, 0.12f), 15);
            AddControl(layouts);
        }
        var export = Ui.Identify(HeaderButton("导出", "export", () => Export(false), compact ? null : Ui.L("导出"), Ui.Canvas),
            "workbench_export");
        export.Background = Ui.Background(Ui.Accent, 18);
        if (!compact)
        {
            var exportWidth = Ui.IsChinese ? "regularExportWidth" : "regularExportEnglishWidth";
            export.SetMinimumWidth(Ui.Unit(WorkbenchDesign.Metric(exportWidth)));
        }
        export.LongClick += (_, e) =>
        {
            e.Handled = true;
            Menu(export, [("视频压制", "project", () => Export(true))]);
        };
        row.AddView(export, compact ? Ui.Unit(43) : -2, Ui.Unit(compact ? 36 : 37));
        return row;

        void AddControl(View button, int width = -2)
        {
            row.AddView(button, new LinearLayout.LayoutParams(width, Ui.Unit(34)) { RightMargin = gap });
        }
    }

    private string ProjectStatus()
    {
        if (Host.State.Flag("projectRecovered"))
        {
            return Ui.L("已恢复未保存的修改");
        }
        var project = Ui.L("AegiNext 工程");
        return Host.State.Flag("mediaAttached") ? project + " · " + DurationLabel() : project;
    }

    private string DurationLabel()
    {
        return WorkbenchData.Clock(Host.State.Number("mediaDuration")).Split('.')[0];
    }

    private LinearLayout HeaderButton(string label, string icon, Action invoke, string? text, Color? color = null)
    {
        var foreground = color ?? Ui.Accent;
        var button = Ui.Stack(true);
        button.Focusable = true;
        button.SetGravity(GravityFlags.Center);
        button.SetPadding(Ui.Unit(9), 0, Ui.Unit(9), 0);
        button.ContentDescription = Ui.L(label);
        button.TooltipText = Ui.L(label);
        button.Click += (_, _) => Ui.Run(invoke);
        button.AddView(Ui.Icon(icon, foreground, 20), Ui.Unit(20), -1);
        if (text is not null)
        {
            var caption = Ui.Label(text, 14);
            caption.SetPadding(Ui.Unit(4), 0, 0, 0);
            caption.SetTextColor(foreground);
            caption.ImportantForAccessibility = ImportantForAccessibility.No;
            button.AddView(caption, -2, -1);
        }
        return button;
    }

    internal View More()
    {
        var items = Ui.Stack();
        items.SetPadding(Ui.Unit(8), Ui.Unit(6), Ui.Unit(8), Ui.Unit(6));
        var group = Group();
        items.AddView(group, -1, -2);
        AddGroupedRow(group, ActionRow("打开工程", "folder", () => Host.Perform("openProject")));
        AddGroupedRow(group, Ui.Identify(ActionRow("工程素材", "assets", screen.ShowAssets), "workbench_assets"));
        AddGroupedRow(group, Ui.Identify(ActionRow("资源库", "styles", OpenEffectLibrary), "workbench_library"));
        AddGroupedRow(group, Ui.Identify(ActionRow("导入字幕", "subtitles", () => Host.Perform("importSubtitles")), "workbench_import_subtitles"));
        AddGroupedRow(group, ActionRow("打开或重新连接媒体", "relink", () => Host.Perform("openMedia")));
        AddGroupedRow(group, ActionRow("保存工程", "save", () => Host.Perform("saveProject")));
        AddGroupedRow(group, ActionRow("字幕和视频压制", "export", () => Export(false)));
        AddGroupedRow(group, Ui.Identify(ActionRow("任务中心", "tasks", Tasks), "workbench_tasks"));
        AddGroupedRow(group, Ui.Identify(ActionRow("设置", "settings", screen.Settings.Show), "workbench_settings"));
        var issue = Host.State["mediaIssue"].Text("message");
        var source = Host.State.Text("mediaDisplayName");
        if (issue.Length > 0 || source.Length > 0)
        {
            var media = Ui.Label(issue.Length > 0 ? issue : Ui.L("媒体") + "　" + source, 14);
            media.SetTextColor(Ui.Secondary);
            media.SetPadding(Ui.Unit(12), Ui.Unit(10), Ui.Unit(12), Ui.Unit(10));
            AddGroupedRow(group, media);
        }
        return Ui.Scroll(items);
    }

    internal View Preview(bool compact)
    {
        var column = Ui.Stack();
        if (!compact)
        {
            var header = Ui.Stack(true);
            header.SetGravity(GravityFlags.CenterVertical);
            header.SetPadding(Ui.Unit(12), 0, Ui.Unit(12), 0);
            header.SetBackgroundColor(Ui.Inset);
            header.AddView(Ui.Icon("preview", Ui.Foreground, 16), Ui.Unit(16), -1);
            header.AddView(Ui.Label(Ui.L("视频预览"), 15, true), WorkbenchUi.Grow(true));
            var duration = Ui.Label(DurationLabel(), 12);
            duration.SetTextColor(Ui.Secondary);
            duration.Typeface = Typeface.Monospace;
            header.AddView(duration, -2, -1);
            column.AddView(header, -1, Ui.Unit(42));
        }
        column.AddView(screen.PreviewAnchor(PreviewEmpty(), PreviewIssue()), WorkbenchUi.Grow());
        column.AddView(PreviewControls(compact), -1, Ui.Unit(43));
        return column;
    }

    private View? PreviewEmpty()
    {
        if (Host.State.Flag("mediaAttached") || Host.State.Rows("sceneTracks").Any(track => track.Rows("clips").Any()))
        {
            return null;
        }
        var empty = Ui.Stack();
        empty.SetGravity(GravityFlags.Center);
        var foreground = Color.ParseColor(Ui.Dark ? "#98989D" : "#242428");
        var icon = Ui.Icon("film", foreground, 44);
        empty.AddView(icon, Ui.Unit(44), Ui.Unit(44));
        var title = Ui.Label(Ui.L("暂无媒体"), 20, true);
        title.SetTextColor(foreground);
        title.SetIncludeFontPadding(false);
        title.SetPadding(0, 0, 0, 0);
        empty.AddView(title, new LinearLayout.LayoutParams(-2, -2) { TopMargin = Ui.Unit(8) });
        empty.SetPadding(0, Ui.Unit(10), 0, Ui.Unit(10));
        empty.LayoutChange += (_, _) =>
        {
            var visible = empty.Height >= Ui.Unit(100);
            icon.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
        };
        return empty;
    }

    private View? PreviewIssue()
    {
        var issue = Host.State["mediaIssue"];
        if (issue is null)
        {
            return null;
        }
        var folder = issue.Text("kind") == "projectFolder";
        var banner = Ui.Stack();
        banner.SetPadding(Ui.Unit(8), Ui.Unit(6), Ui.Unit(8), Ui.Unit(6));
        banner.SetBackgroundColor(WorkbenchUi.WithOpacity(Ui.Inset, 0.95f));
        var message = Ui.Label(issue.Text("message"), 12);
        message.SetMaxLines(2);
        banner.AddView(message, -1, -2);
        var button = ActionRow(folder ? "授权工程文件夹" : "重新连接媒体", folder ? "folder" : "relink",
            () => Host.Perform(folder ? "authorizeDirectory" : "openMedia"));
        banner.AddView(button, -2, Ui.Unit(35));
        return banner;
    }

    private View PreviewControls(bool compact)
    {
        var controls = Ui.Stack(true);
        controls.SetPadding(Ui.Unit(10), 0, Ui.Unit(10), 0);
        controls.SetGravity(GravityFlags.CenterVertical);
        controls.SetBackgroundColor(Ui.Inset);
        var position = Host.PositionSeconds;
        var clock = Ui.Identify(Ui.Label(WorkbenchData.Clock(position), 13), "transport_time");
        clock.Typeface = Typeface.Create(Typeface.Monospace, TypefaceStyle.Bold);
        clock.FontFeatureSettings = "'tnum', 'kern' 0";
        clock.LetterSpacing = 0.02f;
        clock.SetPadding(0, 0, 0, 0);
        clock.SetTextColor(Ui.Accent);
        clock.SetSingleLine();
        var longestTimecode = WorkbenchData.Clock(Math.Max(position, Host.DurationSeconds));
        var widestDigit = "0123456789".MaxBy(digit => clock.Paint.MeasureText(digit.ToString()));
        var widthSample = string.Concat(longestTimecode.Select(character => char.IsAsciiDigit(character) ? widestDigit : character));
        var clockWidth = (int)Math.Ceiling(Layout.GetDesiredWidth(widthSample, clock.Paint));
        controls.AddView(clock, clockWidth, -1);
        controls.AddView(new View(Ui.Activity), WorkbenchUi.Grow(true));
        var previous = Ui.IconButton("上一帧", "previous", () => Host.Perform("stepFrame", new() { ["frames"] = -1 }), Ui.Foreground);
        controls.AddView(previous, Ui.Unit(35), Ui.Unit(37));

        var play = Ui.Identify(Ui.IconButton("播放", Host.IsPlaying ? "pause" : "play", Host.TogglePlayback, Ui.Accent), "transport_play");
        play.Background = Ui.Background(WorkbenchUi.WithOpacity(Ui.Accent, 0.14f), 6);
        if (screen.Cue is not null && Host.State.Flag("canAuditionSubtitle"))
        {
            play.LongClick += (_, e) =>
            {
                e.Handled = true;
                Menu(play,
                [
                    ("试听当前字幕", "subtitles", () => Audition(44)),
                    ("试听入点前", "previous", () => Audition(41)),
                    ("试听出点后", "next", () => Audition(42)),
                    ("试听字幕开头", "play", () => Audition(43)),
                    ("试听字幕结尾", "play", () => Audition(64))
                ]);
            };
        }
        var gap = Ui.Unit(compact ? 9 : 16);
        controls.AddView(play, new LinearLayout.LayoutParams(Ui.Unit(39), Ui.Unit(32)) { LeftMargin = gap, RightMargin = gap });
        var next = Ui.IconButton("下一帧", "next", () => Host.Perform("stepFrame", new() { ["frames"] = 1 }), Ui.Foreground);
        controls.AddView(next, Ui.Unit(35), Ui.Unit(37));
        var loop = Ui.ToolbarButton("循环播放", "repeat", Host.ToggleLoopPlayback, Host.LoopPlayback, checkable: true);
        Ui.Identify(loop, "transport_loop");
        loop.Click += (_, _) => loop.SetState(Host.LoopPlayback);
        controls.AddView(loop, WorkbenchToolbarButton.Size(Ui), WorkbenchToolbarButton.Size(Ui));
        controls.AddView(new View(Ui.Activity), WorkbenchUi.Grow(true));
        controls.AddView(PreviewQuality(), -2, -1);

        var icon = (WorkbenchIcon)play.GetChildAt(0)!;
        void Tick()
        {
            if (!clock.IsAttachedToWindow)
            {
                return;
            }
            var time = WorkbenchData.Clock(Host.PositionSeconds);
            if (clock.Text != time)
            {
                clock.Text = time;
            }
            var playing = Host.IsPlaying;
            loop.SetState(Host.LoopPlayback);
            icon.SetSymbol(playing ? "pause" : "play");
            var actionTitle = Ui.L(playing ? "暂停" : "播放");
            if (play.ContentDescription != actionTitle)
            {
                play.ContentDescription = actionTitle;
            }
            clock.PostDelayed(Tick, playing ? 100 : 350);
        }
        clock.ViewAttachedToWindow += (_, _) => Tick();
        return controls;
    }

    private View PreviewQuality()
    {
        var value = (int)Host.Settings.Number("PreviewQuality", 0);
        var selected = previewQualities.FirstOrDefault(option => option.Value == value, previewQualities[1]);
        var quality = Ui.Identify(Ui.Stack(), "preview_quality");
        quality.SetGravity(GravityFlags.Center);
        quality.SetMinimumWidth(Ui.Unit(44));
        quality.Focusable = true;
        quality.ContentDescription = Ui.L("预览质量");
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            quality.StateDescription = Ui.L(selected.Title);
        }
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.Center);
        var resolution = Ui.Label(selected.Height + "p", 12);
        resolution.Typeface = Typeface.Monospace;
        resolution.SetPadding(0, 0, Ui.Unit(3), 0);
        resolution.ImportantForAccessibility = ImportantForAccessibility.No;
        row.AddView(resolution, -2, -2);
        row.AddView(Ui.Icon("chevron", Ui.Foreground, 11), Ui.Unit(11), Ui.Unit(13));
        quality.AddView(row, -2, -2);
        var frameRate = Host.State.Number("mediaFrameRate");
        var fps = Ui.Label((frameRate > 0 ? frameRate : 30).ToString("G6", CultureInfo.CurrentCulture) + " fps", 11);
        fps.SetPadding(0, 0, 0, 0);
        fps.Typeface = Typeface.Monospace;
        fps.SetTextColor(Ui.Secondary);
        fps.ImportantForAccessibility = ImportantForAccessibility.No;
        quality.AddView(fps, -2, -2);
        quality.Click += (_, _) => Menu(quality, previewQualities.Select(option =>
            (option.Title, "preview", (Action)(() => Host.Perform("setSetting", new()
            {
                ["key"] = "PreviewQuality",
                ["value"] = option.Value
            })))).ToArray());
        return quality;
    }
}
