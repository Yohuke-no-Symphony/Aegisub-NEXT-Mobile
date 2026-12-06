using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchScreen : IDisposable
{
    private static readonly string[] compactTabs = ["timeline", "subtitles", "styles", "effects", "more"];
    internal static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["preview"] = "视频预览",
        ["timeline"] = "时间线",
        ["subtitles"] = "字幕",
        ["styles"] = "样式",
        ["effects"] = "特效",
        ["assets"] = "工程素材",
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
    private string projectId = "";
    private bool compact;
    private bool redrawPending;
    private bool disposed;
    private int lastWidth;
    private int lastHeight;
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
    private View? previewAnchor;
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
    internal SettingsPanel Settings => settings;

    internal WorkbenchScreen(Activity activity, IWorkbenchHost host)
    {
        Ui = new(activity, host);
        Root = new(activity);
        preferences = activity.GetSharedPreferences("workbench-layouts", FileCreationMode.Private)!;
        prefix = "window." + activity.TaskId + ".";
        tab = preferences.GetString(prefix + "tab", "timeline") ?? "timeline";
        dock = LoadDock(preferences.GetString(prefix + "dock", null));
        editors = new(this);
        settings = new(this);
        toolbar = new(this);
        timeline = new(this);
        SceneSurface = new(this);
        content = new FrameLayout(activity);
        mediaSurface = new FrameLayout(activity) { Visibility = ViewStates.Invisible };
        mediaSurface.AddView(host.Preview, -1, -1);
        mediaSurface.AddView(SceneSurface, -1, -1);
        Root.AddView(content, -1, -1);
        Root.AddView(mediaSurface, new FrameLayout.LayoutParams(1, 1));
        Root.LayoutChange += (_, e) =>
        {
            var width = e.Right - e.Left;
            var height = e.Bottom - e.Top;
            if (width > 0 && height > 0 && (width != lastWidth || height != lastHeight))
            {
                lastWidth = width;
                lastHeight = height;
                RequestRender();
            }
        };
        Root.SetOnApplyWindowInsetsListener(new WorkbenchInsets());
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
        tab = value;
        preferences.Edit()!.PutString(prefix + "tab", tab)!.Apply();
        Render();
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

    internal void Render()
    {
        if (disposed)
        {
            return;
        }
        var state = Host.State;
        if (projectId != state.Text("id"))
        {
            projectId = state.Text("id");
            Selection.Clear();
            SelectedTrack = null;
            SelectedLayer = null;
            SelectedCue = null;
            timeline.ResetViewport();
        }
        SelectedTrack ??= state.Rows("tracks").FirstOrDefault()?.Text("id");
        content.RemoveAllViews();
        previewAnchor = null;
        Root.SetBackgroundColor(Ui.Canvas);
        if (state.Flag("welcome"))
        {
            mediaSurface.Visibility = ViewStates.Invisible;
            content.AddView(toolbar.Welcome());
            return;
        }
        var column = Ui.Stack();
        content.AddView(column);
        var density = Ui.Activity.Resources!.DisplayMetrics!.Density;
        var width = (Root.Width - Root.PaddingLeft - Root.PaddingRight) / density;
        var height = (Root.Height - Root.PaddingTop - Root.PaddingBottom) / density;
        compact = Ui.Activity.Resources.Configuration!.SmallestScreenWidthDp < 600 || width < 670 || height < 390;
        column.AddView(toolbar.Header(compact), new LinearLayout.LayoutParams(-1, Ui.Unit(55)));
        if (compact)
        {
            var previewHeight = Math.Max(112, Math.Min(width * 0.58 + 43, height * 0.38));
            column.AddView(Panel("preview"), -1, Ui.Unit((float)previewHeight));
            column.AddView(Panel(tab), WorkbenchUi.Grow());
            var tabs = Ui.Stack(true);
            tabs.SetBackgroundColor(Ui.Inset);
            foreach (var item in compactTabs)
            {
                var button = Ui.Button(Names[item], () => SetTab(item), tab == item);
                button.TextSize = 12;
                button.SetPadding(0, 0, 0, 0);
                tabs.AddView(button, WorkbenchUi.Grow(true));
            }
            column.AddView(tabs, -1, Ui.Unit(48));
        }
        else
        {
            var area = RenderDock(dock);
            area.SetPadding(Ui.Unit(6), Ui.Unit(6), Ui.Unit(6), Ui.Unit(6));
            column.AddView(area, WorkbenchUi.Grow());
        }
        if (previewAnchor == null)
        {
            mediaSurface.Visibility = ViewStates.Invisible;
        }
    }

    internal View PreviewAnchor()
    {
        var anchor = new View(Ui.Activity);
        previewAnchor = anchor;
        void Position()
        {
            if (anchor != previewAnchor || !anchor.IsAttachedToWindow || anchor.Width == 0 || anchor.Height == 0)
            {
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
            area.Background = Ui.Background(Ui.Panel);
            var tabs = Ui.Stack(true);
            foreach (var panel in node.Panels)
            {
                var button = Ui.Button(Names[panel], () =>
                {
                    node.Active = panel;
                    SaveDock();
                    Render();
                }, node.Active == panel);
                button.LongClick += (_, _) => DockOptions(panel, node);
                var startX = 0f;
                var startY = 0f;
                button.Touch += (_, e) =>
                {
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
                        return;
                    }
                    e.Handled = false;
                };
                tabs.AddView(button);
            }
            area.AddView(Ui.Strip(tabs), -1, Ui.Unit(38));
            area.AddView(Panel(node.Active), WorkbenchUi.Grow());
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
                var x = drag.GetX() / Math.Max(1, area.Width);
                var y = drag.GetY() / Math.Max(1, area.Height);
                var edge = Math.Min(x, 1 - x) < Math.Min(y, 1 - y) ?
                    (x < 0.22 ? "left" : x > 0.78 ? "right" : "tab") :
                    (y < 0.22 ? "top" : y > 0.78 ? "bottom" : "tab");
                dock = dock.Dock(data.ToString(), node, edge);
                SaveDock();
                RequestRender();
            };
            return area;
        }
        var split = Ui.Stack(node.Horizontal);
        var first = WorkbenchUi.Grow(node.Horizontal);
        var second = WorkbenchUi.Grow(node.Horizontal);
        first.Weight = node.Ratio;
        second.Weight = 1 - node.Ratio;
        var a = RenderDock(node.First!);
        var b = RenderDock(node.Second!);
        split.AddView(a, first);
        var divider = new View(Ui.Activity);
        divider.SetBackgroundColor(Ui.Line);
        split.AddView(divider, node.Horizontal ? Ui.Unit(8) : -1, node.Horizontal ? -1 : Ui.Unit(8));
        split.AddView(b, second);
        var origin = 0f;
        var ratio = 0f;
        divider.Touch += (_, e) =>
        {
            var ev = e.Event!;
            var xy = node.Horizontal ? ev.RawX : ev.RawY;
            if (ev.ActionMasked == MotionEventActions.Down)
            {
                origin = xy;
                ratio = node.Ratio;
            }
            if (ev.ActionMasked == MotionEventActions.Move)
            {
                var dimension = node.Horizontal ? split.Width : split.Height;
                node.Ratio = Math.Clamp(ratio + (xy - origin) / Math.Max(1, dimension), 0.15f, 0.85f);
                first.Weight = node.Ratio;
                second.Weight = 1 - node.Ratio;
                a.LayoutParameters = first;
                b.LayoutParameters = second;
            }
            if (ev.ActionMasked == MotionEventActions.Up)
            {
                SaveDock();
            }
            e.Handled = true;
        };
        return split;
    }

    private void DockOptions(string panel, DockLayout source)
    {
        var choices = new List<(string, Action)>();
        foreach (var group in dock.Groups().Where(group => group != source || group.Panels.Count > 1))
        {
            choices.Add((Ui.L(Names[group.Active]), () => Ui.Choose("布局", new[] { ("标签", "tab"), ("左侧", "left"), ("右侧", "right"), ("上方", "top"), ("下方", "bottom") }
                .Select(pair => (pair.Item1, (Action)(() =>
                {
                    dock = dock.Dock(panel, group, pair.Item2);
                    SaveDock();
                    Render();
                }))))));
        }
        if (dock.Groups().Sum(group => group.Panels.Count) > 1)
        {
            choices.Add(("隐藏面板", () =>
            {
                dock = dock.Remove(panel)!;
                SaveDock();
                Render();
            }
            ));
        }
        Ui.Choose(Names[panel], choices);
    }

    internal void Layouts()
    {
        var choices = new List<(string, Action)>
        {
            ("标准布局", () =>
            {
                dock = DockLayout.Standard();
                SaveDock();
                Render();
            }),
            ("保存布局", () => Ui.Prompt("布局名称", "", name =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    return;
                }
                preferences.Edit()!.PutString("preset." + name.Trim(), dock.Save().ToJsonString())!.Apply();
            }))
        };
        var visible = dock.Groups().SelectMany(group => group.Panels).ToHashSet();
        foreach (var panel in Names.Keys.Where(p => p != "more" && !visible.Contains(p)))
        {
            choices.Add((Ui.L("显示") + " " + Ui.L(Names[panel]), () =>
            {
                var group = dock.Groups().First();
                group.Panels.Add(panel);
                group.Active = panel;
                SaveDock();
                Render();
            }
            ));
        }
        foreach (var name in preferences.All!.Keys.Where(key => key.StartsWith("preset.")))
        {
            choices.Add((name[7..], () => Ui.Choose(name[7..], [
                ("应用", () =>
                {
                    dock = LoadDock(preferences.GetString(name, null));
                    SaveDock();
                    Render();
                }),
                ("删除", () => preferences.Edit()!.Remove(name)!.Apply())
            ])));
        }
        Ui.Choose("布局", choices);
    }

    private void SaveDock() => preferences.Edit()!.PutString(prefix + "dock", dock.Save().ToJsonString())!.Apply();

    private View Panel(string name)
    {
        if (name == "preview")
        {
            return toolbar.Preview();
        }
        if (name == "timeline")
        {
            var column = Ui.Stack();
            column.AddView(timeline.Tools(), -1, Ui.Unit(38));
            (timeline.Parent as ViewGroup)?.RemoveView(timeline);
            column.AddView(timeline, WorkbenchUi.Grow());
            timeline.RefreshData();
            return column;
        }
        return name switch
        {
            "subtitles" => editors.Subtitles(),
            "styles" => editors.Styles(),
            "effects" => editors.Effects(),
            "assets" => editors.Assets(),
            _ => toolbar.More()
        };
    }

    internal void ShowAssets()
    {
        var panel = editors.Assets();
        new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L("工程素材"))!.SetView(panel)!.SetNegativeButton(Ui.L("关闭"), (_, _) =>
        {
        })!.Show();
    }

    internal bool HandleKey(KeyEvent key) => toolbar.Key(key);
    internal void ClipMenu(JsonObject clip) => editors.ClipMenu(clip);
    internal void TrackMenu(JsonObject track) => editors.TrackMenu(track);
    internal void Timing() => editors.Timing();
    internal void ToggleSceneCanvas(string mode = "select")
    {
        SceneSurface.Activate(SceneSurface.Mode == mode ? "" : mode);
        RequestRender();
    }

    internal void InspectScene() => editors.Scene();
    internal void EditCue(JsonObject cue) => editors.EditCue(cue);
    internal void EditingShortcut(int command) => editors.Shortcut(command);

    public void Dispose()
    {
        disposed = true;
        Host.Changed -= RequestRender;
        timeline.Dispose();
    }
}
