using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchScreen : IDisposable
{
    internal static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["preview"] = "视频预览",
        ["timeline"] = "时间线",
        ["subtitles"] = "字幕",
        ["styles"] = "样式",
        ["effects"] = "特效",
        ["assets"] = "工程素材",
        ["speechAnalysis"] = "语音分析",
        ["more"] = "更多"
    };
    private readonly ISharedPreferences preferences;
    private readonly string prefix;
    private readonly WorkbenchEditors editors;
    private readonly SettingsPanel settings;
    private readonly TimelineSurface timeline;
    private readonly WorkbenchToolbar toolbar;
    internal SceneCanvas SceneSurface
    {
        get;
    }
    private DockLayout dock;
    private string tab;
    private string? subtitleToCenter;
    private string projectId = "";
    private bool compact;
    private bool horizontalTimelineTools;
    private View? compactPreview;
    private int windowContentHeight;
    private int fullPreviewHeight;
    private int keyboardInset;
    private bool redrawPending;
    private bool disposed;
    private int lastWidth;
    private int lastHeight;
    private View? welcomePage;
    private string welcomeAppearance = "";
    internal WorkbenchUi Ui
    {
        get;
    }
    internal IWorkbenchHost Host => Ui.Host;
    internal FrameLayout Root
    {
        get;
    }
    private readonly FrameLayout content;
    private readonly FrameLayout mediaSurface;
    private readonly FrameLayout previewMessages;
    private readonly FrameLayout busyOverlay;
    private View? previewAnchor;
    private string? maskLayer;
    internal string? MaskContour { get; private set; }
    internal string? MaskNode { get; private set; }
    internal event Action? MaskSelectionChanged;
    private long projectWorkspaceGeneration = -1;
    internal string? SelectedLayer
    {
        get; set;
    }
    internal string? SelectedCue
    {
        get; set;
    }
    internal string? SelectedTrack
    {
        get; set;
    }
    internal HashSet<string> Selection { get; } = [];
    internal JsonObject? Track => Host.State.Rows("tracks").FirstOrDefault(r => r.Text("id") == SelectedTrack) ?? Host.State.Rows("tracks").FirstOrDefault();
    internal JsonObject? Cue => Host.State.Rows("tracks").SelectMany(t => t.Rows("cues")).FirstOrDefault(r => r.Text("id") == SelectedCue);
    internal JsonObject? Clip => Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips")).FirstOrDefault(r => r.Text("id") == SelectedLayer);
    internal ISharedPreferences Preferences => preferences;
    internal AudioTrackHeightPreferences AudioTrackHeights { get; }
    internal SettingsPanel Settings => settings;

    internal WorkbenchScreen(Activity activity, IWorkbenchHost host)
    {
        Ui = new(activity, host);
        Root = new(activity);
        preferences = activity.GetSharedPreferences("workbench-layouts", FileCreationMode.Private)!;
        AudioTrackHeights = new(activity);
        var legacyPrefix = "window." + activity.TaskId + ".";
        prefix = "window." + host.State.Text("windowId", activity.TaskId.ToString()) + ".";
        var savedTab = preferences.GetString(prefix + "tab", null) ?? preferences.GetString(legacyPrefix + "tab", null);
        tab = savedTab is not null && (savedTab == "speechAnalysis" || WorkbenchDesign.PhonePanels.Contains(savedTab)) ? savedTab : "timeline";
        var savedDock = preferences.GetString(prefix + "dock", null) ?? preferences.GetString(legacyPrefix + "dock", null);
        dock = LoadDock(savedDock);
        if (prefix != legacyPrefix && (savedTab is not null || savedDock is not null))
        {
            preferences.Edit()!.PutString(prefix + "tab", tab)!.PutString(prefix + "dock", dock.Save().ToJsonString())!.Apply();
        }
        editors = new(this);
        settings = new(this);
        toolbar = new(this);
        timeline = new(this);
        SceneSurface = new(this);
        content = Ui.Identify(new FrameLayout(activity)
        {
            ImportantForAccessibility = ImportantForAccessibility.Yes
        }, "workbench_screen");
        mediaSurface = Ui.Identify(new FrameLayout(activity)
        {
            Visibility = ViewStates.Invisible,
            ContentDescription = Ui.L("视频预览"),
            ImportantForAccessibility = ImportantForAccessibility.Yes
        }, "workbench_preview");
        mediaSurface.AddView(host.Preview, -1, -1);
        mediaSurface.AddView(SceneSurface, -1, -1);
        previewMessages = new FrameLayout(activity);
        mediaSurface.AddView(previewMessages, -1, -1);
        Root.AddView(content, -1, -1);
        Root.AddView(mediaSurface, new FrameLayout.LayoutParams(1, 1));
        busyOverlay = new FrameLayout(activity)
        {
            Clickable = true,
            Focusable = true,
            Visibility = ViewStates.Gone
        };
        var progress = new ProgressBar(activity) { Indeterminate = true };
        busyOverlay.AddView(progress, new FrameLayout.LayoutParams(Ui.Unit(36), Ui.Unit(36), GravityFlags.Center));
        Root.AddView(busyOverlay, -1, -1);
        Root.LayoutChange += (_, e) =>
        {
            var width = e.Right - e.Left;
            var height = e.Bottom - e.Top;
            if (width > 0 && height > 0 && (width != lastWidth || height != lastHeight))
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(30) && (keyboardInset != 0 || Root.FindFocus() is EditText))
                {
                    UpdateKeyboardInset(Math.Max(0, WorkbenchWindow.Read(Ui.Activity).Height - height));
                }
                var widthChanged = width != lastWidth;
                lastWidth = width;
                lastHeight = height;
                if (widthChanged)
                {
                    RequestRender();
                }
                else
                {
                    RequestViewportRender();
                }
            }
        };
        Root.SetOnApplyWindowInsetsListener(new WorkbenchInsets(RequestViewportRender, UpdateKeyboardInset));
        host.Changed += RequestRender;
    }

    private static DockLayout LoadDock(string? json)
    {
        if (json != null)
        {
            try
            {
                return DockLayout.Read(JsonNode.Parse(json)!.AsObject());
            }
            catch (Exception)
            {
                return DockLayout.Standard();
            }
        }
        return DockLayout.Standard();
    }

    internal void SetTab(string value)
    {
        if (tab == "subtitles" && value != tab)
        {
            FlushSubtitleDrafts();
        }
        if (tab != value)
        {
            DismissPanelKeyboard();
            if (value == "timeline")
            {
                timeline.ReturnToViewport(subtitleToCenter == SelectedLayer ? subtitleToCenter : null);
                subtitleToCenter = null;
            }
        }
        tab = value;
        preferences.Edit()!.PutString(prefix + "tab", tab)!.Apply();
        Render();
    }

    internal void CenterSelectedSubtitleOnReturn()
    {
        if (compact && tab == "subtitles")
        {
            subtitleToCenter = SelectedLayer;
        }
    }

    internal void FlushSubtitleDrafts() => editors.FlushSubtitleDrafts();

    private void DismissPanelKeyboard()
    {
        if (Ui.Activity.GetSystemService(Android.Content.Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager keyboard)
        {
            keyboard.HideSoftInputFromWindow(Root.WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
        }
        if (Root.FindFocus() is EditText editor)
        {
            editor.ClearFocus();
        }
    }

    internal void Select(JsonObject clip, bool move = false)
    {
        SelectedLayer = clip.Text("id");
        SelectedCue = clip["subtitleId"]?.ToString();
        SelectedTrack = clip.Text("trackId");
        Selection.Clear();
        Selection.Add(SelectedLayer);
        if (move)
        {
            Host.Seek(clip["start"].Seconds());
        }
        RequestRender();
    }

    internal void RequestRender()
    {
        Root.Post(() =>
        {
            if (redrawPending || disposed)
            {
                return;
            }
            redrawPending = true;
            Root.Post(() =>
            {
                redrawPending = false;
                if (!disposed)
                {
                    Ui.Run(Render);
                }
            });
        });
    }

    private void RequestViewportRender()
    {
        if (Root.FindFocus() is EditText)
        {
            return;
        }
        RequestRender();
    }

    private void UpdateKeyboardInset(int inset)
    {
        if (keyboardInset == inset)
        {
            return;
        }
        keyboardInset = inset;
        if (compactPreview?.LayoutParameters is LinearLayout.LayoutParams layout)
        {
            layout.Height = CompactPreviewHeight();
            compactPreview.LayoutParameters = layout;
        }
    }

    private int CompactPreviewHeight()
    {
        if (keyboardInset == 0)
        {
            return fullPreviewHeight;
        }
        var workspaceHeight = Ui.Unit(WorkbenchDesign.Metric("headerMinimumHeight") +
            WorkbenchDesign.Metric("phoneTabMinimumHeight") + WorkbenchDesign.Metric("phoneTabVerticalInset") * 2 +
            WorkbenchDesign.Metric("phonePanelInset") * 2 + WorkbenchDesign.Metric("previewMinimumHeight"));
        var available = windowContentHeight - keyboardInset - workspaceHeight;
        return available < Ui.Unit(43) ? 0 : Math.Min(fullPreviewHeight, available);
    }

    internal void Render()
    {
        if (disposed)
        {
            return;
        }
        var state = Host.State;
        var busy = state.Flag("projectBusy");
        busyOverlay.Visibility = busy ? ViewStates.Visible : ViewStates.Gone;
        busyOverlay.SetBackgroundColor(WorkbenchUi.WithOpacity(Ui.Canvas, 0.26f));
        busyOverlay.ContentDescription = Ui.L("正在准备工程");
        content.ImportantForAccessibility = busy ? ImportantForAccessibility.NoHideDescendants : ImportantForAccessibility.Yes;
        mediaSurface.ImportantForAccessibility = busy ? ImportantForAccessibility.NoHideDescendants : ImportantForAccessibility.Yes;
        if (projectId != state.Text("id") || projectWorkspaceGeneration != Host.ProjectWorkspaceGeneration)
        {
            projectId = state.Text("id");
            projectWorkspaceGeneration = Host.ProjectWorkspaceGeneration;
            Selection.Clear();
            var workspace = Host.ProjectWorkspace;
            SelectedTrack = workspace.TrackId?.ToString();
            SelectedLayer = workspace.LayerId?.ToString();
            SelectedCue = workspace.CueId?.ToString();
            if (SelectedLayer is { } layer && Clip != null)
            {
                Selection.Add(layer);
            }
            else
            {
                SelectedLayer = null;
            }
            if (Cue == null)
            {
                SelectedCue = null;
            }
            if (SelectedTrack != Track?.Text("id") &&
                !state.Rows("sceneTracks").Any(track => track.Text("id") == SelectedTrack))
            {
                SelectedTrack = null;
            }
            subtitleToCenter = null;
            maskLayer = null;
            MaskContour = null;
            MaskNode = null;
            timeline.ResetViewport();
        }
        SelectedTrack ??= state.Rows("tracks").FirstOrDefault()?.Text("id");
        if (!state.Flag("welcome"))
        {
            Host.SetWorkspaceSelection(SelectedTrack, SelectedCue, SelectedLayer);
        }
        Root.SetBackgroundColor(Ui.Canvas);
        var window = WorkbenchWindow.Read(Ui.Activity);
        if (state.Flag("welcome"))
        {
            compactPreview = null;
            mediaSurface.Visibility = ViewStates.Invisible;
            previewAnchor = null;
            var landscapePhone = window.LandscapePhone;
            var appearance = $"{Ui.Dark}:{Ui.Accent.ToArgb()}:{Host.Settings.Text("Language", "system")}:{landscapePhone}";
            if (welcomePage is null || welcomeAppearance != appearance)
            {
                content.RemoveAllViews();
                welcomePage = toolbar.Welcome(landscapePhone);
                content.AddView(welcomePage);
                welcomeAppearance = appearance;
            }
            toolbar.RefreshWelcome();
            return;
        }
        welcomePage = null;
        toolbar.CloseWelcome();
        content.RemoveAllViews();
        previewAnchor = null;
        compactPreview = null;
        var column = Ui.Stack();
        content.AddView(column);
        var width = window.Width / window.Density;
        var height = window.Height / window.Density;
        windowContentHeight = window.Height;
        compact = window.Compact;
        horizontalTimelineTools = window.HorizontalTimelineTools;
        column.AddView(toolbar.Header(compact), -1, -2);
        column.AddView(Ui.Separator(), -1, 1);
        if (compact)
        {
            var preview = toolbar.Preview(true);
            var inset = Ui.Unit(WorkbenchDesign.Metric("phonePanelInset"));
            var panel = new FrameLayout(Ui.Activity);
            panel.SetPadding(inset, inset, inset, inset);
            panel.SetBackgroundColor(Ui.Panel);
            panel.AddView(Panel(tab), -1, -1);
            if (window.LandscapePhone && tab is "more" or "speechAnalysis")
            {
                var split = Ui.Stack(true);
                var ratio = WorkbenchDesign.Metric("phoneLandscapePreviewWidthRatio");
                split.AddView(preview, new LinearLayout.LayoutParams(0, -1, ratio));
                split.AddView(Ui.Separator(), 1, -1);
                split.AddView(panel, new LinearLayout.LayoutParams(0, -1, 1 - ratio));
                column.AddView(split, WorkbenchUi.Grow());
            }
            else
            {
                var previewHeight = Math.Max(WorkbenchDesign.Metric("previewMinimumHeight"),
                    Math.Min(width * WorkbenchDesign.Metric("previewWidthRatio") + WorkbenchDesign.Metric("previewWidthOffset"),
                        height * WorkbenchDesign.Metric("previewHeightRatio")));
                fullPreviewHeight = Ui.Unit(previewHeight);
                compactPreview = preview;
                column.AddView(preview, -1, CompactPreviewHeight());
                column.AddView(Ui.Separator(), -1, 1);
                column.AddView(panel, WorkbenchUi.Grow());
            }
            column.AddView(Ui.Separator(), -1, 1);
            column.AddView(PhoneTabs(), -1, -2);
        }
        else
        {
            var outer = Ui.Unit(WorkbenchDesign.Metric("dockOuterInset"));
            var area = new FrameLayout(Ui.Activity);
            area.SetPadding(outer, outer, outer, outer);
            area.AddView(RenderDock(dock), -1, -1);
            column.AddView(area, WorkbenchUi.Grow());
        }
        if (previewAnchor == null)
        {
            mediaSurface.Visibility = ViewStates.Invisible;
        }
    }

    private View PhoneTabs()
    {
        var tabs = Ui.Stack(true);
        tabs.SetBackgroundColor(Ui.Inset);
        var side = Ui.Unit(WorkbenchDesign.Metric("phoneTabInset"));
        var vertical = Ui.Unit(WorkbenchDesign.Metric("phoneTabVerticalInset"));
        var spacing = Ui.Unit(WorkbenchDesign.Metric("phoneTabSpacing"));
        tabs.SetPadding(side, vertical, side, vertical);
        foreach (var item in WorkbenchDesign.PhonePanels)
        {
            var isSelected = tab == item || tab == "speechAnalysis" && item == "more";
            var foreground = isSelected ? Ui.Accent : Ui.Secondary;
            var title = Ui.L(Names[item]);
            var button = Ui.Identify(Ui.Stack(), "phone_" + item);
            button.SetGravity(GravityFlags.Center);
            button.Focusable = true;
            button.Selected = isSelected;
            button.ContentDescription = title;
            button.Click += (_, _) => SetTab(item);
            if (isSelected)
            {
                button.Background = Ui.Background(WorkbenchUi.WithOpacity(Ui.Accent,
                    WorkbenchDesign.Metric("phoneTabSelectedOpacity")), WorkbenchDesign.Metric("phoneTabRadius"));
            }
            var icon = Ui.Icon(item, foreground, WorkbenchDesign.Metric("phoneTabIconSize"));
            var iconHeight = Ui.Unit(WorkbenchDesign.Metric("phoneTabIconHeight"));
            button.AddView(icon, iconHeight, iconHeight);
            var caption = Ui.Label(title, 11);
            caption.SetPadding(0, 0, 0, 0);
            caption.SetIncludeFontPadding(false);
            caption.SetSingleLine();
            caption.SetTextColor(foreground);
            caption.ImportantForAccessibility = ImportantForAccessibility.No;
            button.AddView(caption, new LinearLayout.LayoutParams(-2, -2) { TopMargin = spacing });
            tabs.AddView(button, new LinearLayout.LayoutParams(0, Ui.Unit(WorkbenchDesign.Metric("phoneTabMinimumHeight")), 1)
            {
                LeftMargin = item == WorkbenchDesign.PhonePanels[0] ? 0 : spacing
            });
        }
        return tabs;
    }

    internal View PreviewAnchor(View? empty, View? issue)
    {
        previewMessages.RemoveAllViews();
        if (empty is not null)
        {
            previewMessages.AddView(empty, new FrameLayout.LayoutParams(-1, -1, GravityFlags.Center));
        }
        if (issue is not null)
        {
            previewMessages.AddView(issue, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Bottom));
        }
        var anchor = new View(Ui.Activity);
        anchor.SetBackgroundColor(Color.Black);
        previewAnchor = anchor;
        void Position()
        {
            if (anchor != previewAnchor || !anchor.IsAttachedToWindow)
            {
                return;
            }
            if (anchor.Width == 0 || anchor.Height == 0)
            {
                mediaSurface.Visibility = ViewStates.Invisible;
                return;
            }
            var rootLocation = new int[2];
            var anchorLocation = new int[2];
            Root.GetLocationInWindow(rootLocation);
            anchor.GetLocationInWindow(anchorLocation);
            var left = anchorLocation[0] - rootLocation[0] - Root.PaddingLeft;
            var top = anchorLocation[1] - rootLocation[1] - Root.PaddingTop;
            var layout = (FrameLayout.LayoutParams)mediaSurface.LayoutParameters!;
            if (layout.LeftMargin != left || layout.TopMargin != top || layout.Width != anchor.Width || layout.Height != anchor.Height)
            {
                layout.LeftMargin = left;
                layout.TopMargin = top;
                layout.Width = anchor.Width;
                layout.Height = anchor.Height;
                mediaSurface.LayoutParameters = layout;
            }
            mediaSurface.Visibility = ViewStates.Visible;
        }
        anchor.LayoutChange += (_, _) => anchor.Post(Position);
        return anchor;
    }

    private View RenderDock(DockLayout node)
    {
        if (node.IsGroup)
        {
            var area = Ui.Stack();
            var radius = WorkbenchDesign.Metric("dockCornerRadius");
            area.Background = Ui.Background(Ui.Panel, radius);
            area.Foreground = Ui.Background(Color.Transparent, radius, true);
            area.ClipToOutline = true;
            if (node.Panels.Count > 1)
            {
                var tabs = Ui.Stack(true);
                foreach (var panel in node.Panels)
                {
                    tabs.AddView(DockTab(node, panel), -2, -1);
                }
                var strip = Ui.Strip(tabs);
                strip.SetBackgroundColor(Ui.Inset);
                area.AddView(strip, -1, Ui.Unit(WorkbenchDesign.Metric("dockTabHeight")));
                area.AddView(Ui.Separator(), -1, 1);
            }
            var panelView = Panel(node.Active);
            Ui.ContextMenu(panelView, () => DockOptions(node.Active, node));
            area.AddView(panelView, WorkbenchUi.Grow());
            area.Drag += (_, e) =>
            {
                var drag = e.Event!;
                if (drag.LocalState is not Java.Lang.String data || !Names.ContainsKey(data.ToString()))
                {
                    e.Handled = false;
                    return;
                }
                e.Handled = true;
                if (drag.Action != DragAction.Drop)
                {
                    return;
                }
                dock = dock.Dock(data.ToString(), node, "tab");
                SaveDock();
                RequestRender();
            };
            return area;
        }
        return RenderSplit(node);
    }

    private View DockTab(DockLayout node, string panel)
    {
        var selected = node.Active == panel;
        var foreground = selected ? Ui.Accent : Ui.Secondary;
        var button = Ui.Identify(new FrameLayout(Ui.Activity), "dock_" + panel);
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.Center);
        row.SetPadding(Ui.Unit(13), 0, Ui.Unit(13), 0);
        row.AddView(Ui.Icon(panel, foreground, 16), Ui.Unit(17), -1);
        var title = Ui.Label(Ui.L(Names[panel]), 15, true);
        title.SetPadding(Ui.Unit(6), 0, 0, 0);
        title.SetTextColor(foreground);
        title.SetSingleLine();
        title.ImportantForAccessibility = ImportantForAccessibility.No;
        row.AddView(title, -2, -1);
        button.AddView(row, -2, -1);
        if (selected)
        {
            var underline = new View(Ui.Activity);
            underline.SetBackgroundColor(Ui.Accent);
            button.AddView(underline, new FrameLayout.LayoutParams(-1,
                Ui.Unit(WorkbenchDesign.Metric("dockTabUnderlineHeight")), GravityFlags.Bottom));
        }
        button.ContentDescription = Ui.L(Names[panel]);
        button.Focusable = true;
        button.Selected = selected;
        button.Click += (_, _) =>
        {
            if (node.Active == "subtitles" && panel != node.Active)
            {
                FlushSubtitleDrafts();
            }
            if (node.Active != panel)
            {
                DismissPanelKeyboard();
            }
            node.Active = panel;
            SaveDock();
            Render();
        };
        Ui.ContextMenu(button, () => DockOptions(panel, node));
        var startX = 0f;
        var startY = 0f;
        button.Touch += (_, e) =>
        {
            e.Handled = false;
            var motion = e.Event!;
            if (motion.ActionMasked == MotionEventActions.Down)
            {
                startX = motion.RawX;
                startY = motion.RawY;
            }
            if (motion.ActionMasked == MotionEventActions.Move &&
                (Math.Abs(motion.RawX - startX) > Ui.Unit(12) || Math.Abs(motion.RawY - startY) > Ui.Unit(12)))
            {
                var data = ClipData.NewPlainText("AegiNext dock panel", panel);
                e.Handled = button.StartDragAndDrop(data, new View.DragShadowBuilder(button), new Java.Lang.String(panel), 0);
            }
        };
        return button;
    }

    private View RenderSplit(DockLayout node)
    {
        var split = Ui.Stack(node.Horizontal);
        var first = WorkbenchUi.Grow(node.Horizontal);
        var second = WorkbenchUi.Grow(node.Horizontal);
        first.Weight = node.Ratio;
        second.Weight = 1 - node.Ratio;
        var a = RenderDock(node.First!);
        var b = RenderDock(node.Second!);
        split.AddView(a, first);
        var dividerSize = Ui.Unit(WorkbenchDesign.Metric("dockDividerSize"));
        var divider = new FrameLayout(Ui.Activity)
        {
            ContentDescription = Ui.L("调整分隔条"),
            Focusable = true
        };
        var grip = new View(Ui.Activity) { Background = Ui.Background(Ui.Line, 2) };
        divider.AddView(grip, new FrameLayout.LayoutParams(
            Ui.Unit(node.Horizontal ? 3 : 34), Ui.Unit(node.Horizontal ? 34 : 3), GravityFlags.Center));
        split.AddView(divider, node.Horizontal ? dividerSize : -1, node.Horizontal ? -1 : dividerSize);
        split.AddView(b, second);
        var origin = 0f;
        var initialPosition = 0f;
        var displayedRatio = node.Ratio;
        var available = 0f;
        var minimum = 0f;
        void Show(float position)
        {
            if (available <= 0)
            {
                return;
            }
            displayedRatio = Math.Clamp(position, minimum, available - minimum) / available;
            if (Math.Abs(first.Weight - displayedRatio) > 0.0001f)
            {
                first.Weight = displayedRatio;
                second.Weight = 1 - displayedRatio;
                a.LayoutParameters = first;
                b.LayoutParameters = second;
            }
        }
        void Commit()
        {
            node.Ratio = Math.Clamp(displayedRatio, 0.15f, 0.85f);
            SaveDock();
        }
        split.LayoutChange += (_, _) =>
        {
            var next = Math.Max(0, (node.Horizontal ? split.Width : split.Height) - dividerSize);
            if (available != next)
            {
                available = next;
                minimum = Math.Min(Ui.Unit(WorkbenchDesign.Metric(node.Horizontal ? "dockMinimumWidth" : "dockMinimumHeight")),
                    available * WorkbenchDesign.Metric("dockMinimumRatio"));
                Show(available * node.Ratio);
            }
        };
        divider.Touch += (_, e) =>
        {
            var ev = e.Event!;
            var xy = node.Horizontal ? ev.RawX : ev.RawY;
            switch (ev.ActionMasked)
            {
                case MotionEventActions.Down:
                    origin = xy;
                    initialPosition = displayedRatio * available;
                    grip.Background = Ui.Background(Ui.Accent, 2);
                    break;
                case MotionEventActions.Move:
                    Show(initialPosition + xy - origin);
                    break;
                case MotionEventActions.Up:
                    Show(initialPosition + xy - origin);
                    Commit();
                    grip.Background = Ui.Background(Ui.Line, 2);
                    break;
                case MotionEventActions.Cancel:
                    Show(available * node.Ratio);
                    grip.Background = Ui.Background(Ui.Line, 2);
                    break;
            }
            e.Handled = true;
        };
        divider.KeyPress += (_, e) =>
        {
            var increase = node.Horizontal ? Keycode.DpadRight : Keycode.DpadDown;
            var decrease = node.Horizontal ? Keycode.DpadLeft : Keycode.DpadUp;
            if (e.Event?.Action == KeyEventActions.Down && (e.KeyCode == increase || e.KeyCode == decrease))
            {
                Show((displayedRatio + (e.KeyCode == increase ? 0.05f : -0.05f)) * available);
                Commit();
                e.Handled = true;
            }
        };
        return split;
    }

    private IEnumerable<WorkbenchMenuItem> DockOptions(string panel, DockLayout source)
    {
        foreach (var group in dock.Groups().Where(group => group != source))
        {
            yield return new(Names[group.Active], Icon: group.Active, Children: () => Positions(panel, group));
        }
        if (dock.Groups().Sum(group => group.Panels.Count) > 1)
        {
            yield return new("隐藏面板", () =>
            {
                dock = dock.Remove(panel)!;
                SaveDock();
                Render();
            }, Destructive: true);
        }
    }

    internal void Layouts()
    {
        var form = new WorkbenchForm(Ui, "工作台布局", "layouts", "完成");
        form.Header.RemoveView(form.CloseButton);
        form.Header.AddView(form.CloseButton, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));

        var builtIn = form.Section("内置布局");
        form.AddRow(builtIn, toolbar.ActionRow("标准", "layouts", () => Apply(DockLayout.Standard())));
        form.AddRow(builtIn, toolbar.ActionRow("打轴", "timeline", () => Apply(DockLayout.Timing())));
        form.AddRow(builtIn, toolbar.ActionRow("特效", "effects", () => Apply(DockLayout.Effects())));

        var personal = form.Section("个人布局");
        var input = new EditText(Ui.Activity) { Hint = Ui.L("布局名称"), TextSize = 15 };
        input.SetSingleLine();
        input.SetPadding(Ui.Unit(12), 0, Ui.Unit(4), 0);
        input.SetBackgroundColor(Color.Transparent);
        var saveRow = Ui.Stack(true);
        saveRow.SetGravity(GravityFlags.CenterVertical);
        saveRow.AddView(input, WorkbenchUi.Grow(true));
        var save = Ui.Button("保存当前布局", () =>
        {
            var name = input.Text?.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                var order = SavedLayouts();
                if (!order.Contains(name))
                {
                    order.Add(name);
                }
                preferences.Edit()!.PutString("preset." + name, dock.Save().ToJsonString())!
                    .PutString("presets.order", WorkbenchData.List(order).ToJsonString())!.Apply();
                input.Text = "";
                UpdatePresets();
            }
        });
        save.SetTextColor(Ui.Accent);
        saveRow.AddView(save, -2, -2);
        input.TextChanged += (_, _) => UpdateSave();
        UpdateSave();
        UpdatePresets();

        var hidden = form.Section("恢复隐藏的面板");
        UpdateHidden();
        form.Show();

        void Apply(DockLayout layout)
        {
            dock = layout;
            SaveDock();
            Render();
            form.Dismiss();
        }

        void UpdateSave()
        {
            save.Enabled = !string.IsNullOrWhiteSpace(input.Text);
            save.Alpha = save.Enabled ? 1f : 0.4f;
        }

        void UpdatePresets()
        {
            personal.RemoveAllViews();
            foreach (var name in SavedLayouts())
            {
                var key = "preset." + name;
                var entry = toolbar.ActionRow(name, "layouts",
                    () => Apply(LoadDock(preferences.GetString(key, null))), verbatim: true);
                entry.SetBackgroundColor(Ui.Panel);
                var remove = Ui.Button("删除", () =>
                {
                    var order = SavedLayouts();
                    order.Remove(name);
                    preferences.Edit()!.Remove(key)!.PutString("presets.order", WorkbenchData.List(order).ToJsonString())!.Apply();
                    UpdatePresets();
                });
                remove.SetBackgroundColor(Color.ParseColor(Ui.Dark ? "#B73638" : "#CB2930"));
                remove.SetTextColor(Color.White);
                form.AddRow(personal, new WorkbenchSwipeRow(Ui, entry, remove));
            }
            form.AddRow(personal, saveRow);
        }

        void UpdateHidden()
        {
            hidden.RemoveAllViews();
            var visible = dock.Groups().SelectMany(group => group.Panels).ToHashSet();
            foreach (var panel in Names.Keys.Where(panel => !visible.Contains(panel)))
            {
                var row = toolbar.ActionRow(Names[panel], panel, anchor =>
                    Ui.Menu(anchor, dock.Groups().Select(target => new WorkbenchMenuItem(Names[target.Active],
                        Icon: target.Active, Children: () => Positions(panel, target, UpdateHidden)))));
                form.AddRow(hidden, row);
            }
        }
    }

    private List<string> SavedLayouts()
    {
        var saved = preferences.All!.Keys.Where(key => key.StartsWith("preset.", StringComparison.Ordinal))
            .Select(key => key[7..]).ToHashSet(StringComparer.Ordinal);
        var order = new List<string>();
        try
        {
            if (JsonNode.Parse(preferences.GetString("presets.order", "[]")!) is JsonArray names)
            {
                order.AddRange(names.Select(name => name?.ToString()).OfType<string>().Where(saved.Remove));
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }
        order.AddRange(saved.Order(StringComparer.CurrentCulture));
        return order;
    }

    private IEnumerable<WorkbenchMenuItem> Positions(string panel, DockLayout target, Action? after = null)
    {
        var positions = new[] { ("放入标签组", "tab"), ("停靠左侧", "left"), ("停靠右侧", "right"), ("停靠上方", "top"), ("停靠下方", "bottom") };
        return positions.Select(position => new WorkbenchMenuItem(position.Item1, () =>
        {
            dock = dock.Dock(panel, target, position.Item2);
            SaveDock();
            Render();
            after?.Invoke();
        }));
    }

    private void SaveDock() => preferences.Edit()!.PutString(prefix + "dock", dock.Save().ToJsonString())!.Apply();

    private View Panel(string name)
    {
        if (name == "preview")
        {
            return toolbar.Preview(false);
        }
        if (name == "timeline")
        {
            var column = Ui.Identify(Ui.Stack(), "workbench_timeline");
            column.ImportantForAccessibility = ImportantForAccessibility.Yes;
            column.AddView(timeline.HeaderView(), -1, Ui.Unit(42));
            (timeline.Parent as ViewGroup)?.RemoveView(timeline);
            var tools = Ui.Identify(timeline.Tools(!horizontalTimelineTools), "workbench_timeline_tools");
            tools.ImportantForAccessibility = ImportantForAccessibility.Yes;
            if (horizontalTimelineTools)
            {
                column.AddView(tools, -1, Ui.Unit(38));
                column.AddView(timeline, WorkbenchUi.Grow());
            }
            else
            {
                var layout = Ui.Stack(true);
                layout.AddView(tools, Ui.Unit(38), -1);
                layout.AddView(timeline, WorkbenchUi.Grow(true));
                column.AddView(layout, WorkbenchUi.Grow());
            }
            column.AddView(timeline.ClassicHint(), -1, -2);
            timeline.RefreshData();
            return column;
        }
        return name switch
        {
            "subtitles" => editors.Subtitles(),
            "styles" => editors.Styles(),
            "effects" => editors.Effects(),
            "assets" => editors.Assets(),
            "speechAnalysis" => new SpeechAnalysisPanel(this).Build(),
            _ => toolbar.More()
        };
    }

    internal void ShowAssets()
    {
        var form = new WorkbenchForm(Ui, "工程素材", "assets", scroll: false);
        form.Rows.SetPadding(0, 0, 0, 0);
        form.Rows.AddView(editors.Assets(), WorkbenchUi.Grow());
        form.Show();
    }

    internal bool HandleKey(KeyEvent key) => toolbar.Key(key);
    internal IEnumerable<WorkbenchMenuItem> ClipMenu(JsonObject clip) => editors.ClipMenu(clip);
    internal IEnumerable<WorkbenchMenuItem> TrackMenu(JsonObject track, EditingTimestamp? creationTime = null) => editors.TrackMenu(track, creationTime);
    internal void ShowSpeech()
    {
        FlushSubtitleDrafts();
        if (compact)
        {
            SetTab("speechAnalysis");
            return;
        }
        var group = dock.Groups().FirstOrDefault(value => value.Panels.Contains("speechAnalysis"))
            ?? dock.Groups().FirstOrDefault(value => value.Panels.Contains("subtitles")) ?? dock.Groups().First();
        dock = dock.Dock("speechAnalysis", group, "tab");
        SaveDock();
        Render();
    }

    internal void EnsureSpeechDraftsCommitted()
    {
        if (editors.HasSubtitleDrafts)
        {
            throw new InvalidOperationException("请先完成字幕编辑。");
        }
    }

    internal void FocusSpeech(string candidate, double start, double end)
    {
        Host.SpeechReview.Focused = candidate;
        Host.Seek(start);
        timeline.FocusSpeech(start, end);
    }

    internal void RefreshSpeechTimeline() => timeline.RefreshSpeech();
    internal void ToggleSceneCanvas(string mode = "select")
    {
        SceneSurface.Activate(SceneSurface.Mode == mode ? "" : mode);
    }

    internal void SynchronizeMaskSelection(JsonObject? mask, string? nodeId = null)
    {
        if (maskLayer != SelectedLayer)
        {
            maskLayer = SelectedLayer;
            MaskContour = null;
            MaskNode = null;
        }
        nodeId ??= MaskNode;
        var contours = mask.Rows("contours").ToArray();
        var contour = contours.FirstOrDefault(row => row.Text("id") == MaskContour &&
            (nodeId is null || row.Rows("nodes").Any(node => node.Text("id") == nodeId)))
            ?? contours.FirstOrDefault(row => nodeId is not null && row.Rows("nodes").Any(node => node.Text("id") == nodeId))
            ?? contours.FirstOrDefault(row => row.Text("id") == MaskContour)
            ?? contours.FirstOrDefault();
        var nodes = contour.Rows("nodes");
        MaskContour = contour?["id"]?.ToString();
        MaskNode = (nodes.FirstOrDefault(node => node.Text("id") == nodeId) ?? nodes.FirstOrDefault())?["id"]?.ToString();
    }

    internal void SelectMaskNode(JsonObject mask, string id)
    {
        var previous = MaskNode;
        SynchronizeMaskSelection(mask, id);
        if (previous != MaskNode)
        {
            SceneSurface.Invalidate();
            MaskSelectionChanged?.Invoke();
        }
    }

    internal IEnumerable<WorkbenchMenuItem> SceneActions() => new SceneEditor(this, Clip).Actions();
    internal void EditCue(JsonObject cue) => editors.EditCue(cue);
    internal void EditingShortcut(int command) => editors.Shortcut(command);

    public void Dispose()
    {
        disposed = true;
        settings.Close();
        Host.Changed -= RequestRender;
        timeline.Dispose();
        AudioTrackHeights.Dispose();
    }
}
