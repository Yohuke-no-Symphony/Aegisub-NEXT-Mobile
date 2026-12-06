using Android.App;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchEditors(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private readonly HashSet<string> checkedCues = [];
    private string? folder;
    private string? selectedPreset;
    private string? selectedEffect;
    private string? selectedEffectInstance;
    private string? effectLayer;
    private readonly SceneAnimationPanel animation = new(screen);
    private readonly Dictionary<string, JsonObject> effectDrafts = new(StringComparer.Ordinal);
    private bool multi;
    private bool assetIcons = true;
    private string? tagFilter;
    private string? subtitleProject;
    private string? subtitleTrack;
    private string? subtitleFocus;
    private readonly Dictionary<string, string> subtitleDrafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonObject> styleDrafts = new(StringComparer.Ordinal);

    internal View Subtitles()
    {
        var column = Ui.Stack();
        var tools = Ui.Stack(true);
        tools.Id = Resource.Id.subtitles_toolbar;
        var track = screen.Track;
        SynchronizeEditingProject();
        if (track.Text("id") != subtitleTrack)
        {
            subtitleTrack = track.Text("id");
            checkedCues.Clear();
        }
        tools.AddView(Ui.Button(track?.Text("name") ?? "字幕轨道", () =>
        {
            var choices = Host.State.Rows("tracks").Select(item => (item.Text("name"), (Action)(() =>
            {
                CommitSubtitleDrafts();
                screen.SelectedTrack = item.Text("id");
                screen.SelectedLayer = screen.SelectedCue = null;
                screen.Selection.Clear();
                subtitleFocus = null;
                checkedCues.Clear();
                screen.RequestRender();
            }))).ToList();
            if (Host.State.Rows("sceneTracks").FirstOrDefault(item => item.Text("id") == track.Text("id")) is { } sceneTrack)
            {
                choices.Add(("管理当前轨道", () => TrackMenu(sceneTrack)));
            }
            choices.Add(("新建轨道", () => Ui.Prompt("轨道名称", "", name => Ui.Command("appendTrack", new() { ["name"] = name }))));
            Ui.Choose("字幕轨道", choices);
        }));
        var addCue = Ui.Button("添加字幕", AddCue, symbol: "＋");
        addCue.Id = Resource.Id.subtitles_add;
        tools.AddView(addCue);
        tools.AddView(Ui.Button("颜色标签筛选", () =>
        {
            var options = Host.State.Rows("colorTags").Select(t => (t.Text("name"), (Action)(() =>
            {
                Filter(t.Text("id"));
            }))).ToList();
            options.Insert(0, ("所有字幕", () =>
            {
                Filter(null);
            }
            ));
            options.Insert(1, ("未标记", () =>
            {
                Filter("");
            }
            ));
            Ui.Choose("颜色标签筛选", options);
        }, tagFilter != null, "≡"));
        tools.AddView(Ui.Button("多选", ToggleSubtitleSelection, multi, "☑"));
        var details = Ui.Button("字幕详情", () =>
        {
            if (screen.Cue is { } selected)
            {
                EditCue(selected);
            }
        }, symbol: "✎");
        details.Enabled = SelectedIds().Length == 1;
        tools.AddView(details);
        tools.AddView(Ui.Button("字幕工具", SubtitleTools, symbol: "⋯"));
        var toolbar = new FrameLayout(Ui.Activity);
        toolbar.SetBackgroundColor(Ui.Inset);
        toolbar.AddView(Ui.Strip(tools), -1, -1);
        toolbar.AddView(Ui.Separator(), new FrameLayout.LayoutParams(-1, 1, GravityFlags.Bottom));
        column.AddView(toolbar, -1, Ui.Unit(42));
        var cues = track.Rows("cues").Where(c => tagFilter == null || c.Text("colorTagId") == tagFilter).ToArray();
        if (cues.Length == 0)
        {
            var empty = Ui.Stack();
            empty.SetGravity(GravityFlags.Center);
            var icon = Ui.Icon("subtitles", WorkbenchDesign.Color("formLabel", Ui.Dark), 54);
            empty.AddView(icon, Ui.Unit(56), Ui.Unit(52));
            var label = Ui.Label(Ui.L(tagFilter == null ? "暂无字幕" : "没有符合筛选条件的字幕"), 22, true);
            label.Gravity = GravityFlags.Center;
            label.SetTextColor(WorkbenchDesign.Color("formForeground", Ui.Dark));
            empty.AddView(label, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Ui.Unit(17) });
            empty.AddView(Ui.Button(tagFilter == null ? "添加字幕" : "显示全部字幕", () =>
            {
                if (tagFilter == null)
                {
                    AddCue();
                }
                else
                {
                    Filter(null);
                }
            }, true));
            column.AddView(empty, WorkbenchUi.Grow());
            return column;
        }
        var list = new ListView(Ui.Activity)
        {
            DividerHeight = 1,
            CacheColorHint = Android.Graphics.Color.Transparent,
            ItemsCanFocus = true,
            DescendantFocusability = DescendantFocusability.AfterDescendants
        };
        var adapter = new SubtitleRowsAdapter(Ui, cues, id => multi ? checkedCues.Contains(id) : screen.SelectedCue == id, multi,
            !Host.Settings.Flag("SubtitleListHideTimes"), !Host.Settings.Flag("SubtitleListHideDuration"),
            id => subtitleDrafts.GetValueOrDefault(id), cue =>
            {
                PickSubtitle(cue);
                details.Enabled = SelectedIds().Length == 1;
            }, SubtitleRowMenu,
            (cue, draft) => subtitleDrafts[cue.Text("id")] = draft, CommitSubtitleDraft, cue =>
            {
                var next = Array.IndexOf(cues, cue) + 1;
                if (next > 0 && next < cues.Length)
                {
                    PickSubtitle(cues[next]);
                    subtitleFocus = cues[next].Text("id");
                    screen.RequestRender();
                }
            }, () => subtitleFocus, (id, focused) =>
            {
                if (focused)
                {
                    subtitleFocus = id;
                }
                else if (subtitleFocus == id)
                {
                    subtitleFocus = null;
                }
            });
        list.Adapter = adapter;
        column.AddView(list, WorkbenchUi.Grow());
        if (subtitleFocus is { } focus)
        {
            var row = Array.FindIndex(cues, cue => cue.Text("id") == focus);
            if (row >= 0)
            {
                adapter.FocusAfterLayout(list, row, () => subtitleFocus == focus);
            }
        }
        return column;

        void Filter(string? filter)
        {
            CommitSubtitleDrafts();
            tagFilter = filter;
            subtitleFocus = null;
            checkedCues.Clear();
            screen.RequestRender();
        }
    }

    private void AddCue()
    {
        CommitSubtitleDrafts();
        var before = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues")).Select(cue => cue.Text("id")).ToHashSet();
        var from = Host.PositionSeconds;
        Ui.Command("appendCue", new()
        {
            ["trackId"] = screen.Track?["id"]?.ToString(),
            ["text"] = "",
            ["start"] = EditingTimestamp.FromSeconds(from).Write(),
            ["end"] = EditingTimestamp.FromSeconds(from + 2).Write()
        });
        var added = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues")).FirstOrDefault(cue => !before.Contains(cue.Text("id")));
        if (added != null)
        {
            tagFilter = null;
            multi = false;
            checkedCues.Clear();
            PickSubtitle(added);
            subtitleFocus = added.Text("id");
            screen.RequestRender();
        }
    }

    private void SynchronizeEditingProject()
    {
        var project = Host.State.Text("id");
        if (project != subtitleProject)
        {
            subtitleProject = project;
            subtitleDrafts.Clear();
            styleDrafts.Clear();
            effectDrafts.Clear();
            subtitleFocus = null;
            selectedPreset = null;
            selectedEffect = null;
            selectedEffectInstance = null;
            effectLayer = null;
            animation.Reset();
            checkedCues.Clear();
            multi = false;
            tagFilter = null;
        }
    }

    private void CommitSubtitleDraft(JsonObject cue)
    {
        var id = cue.Text("id");
        if (subtitleProject != Host.State.Text("id") || !subtitleDrafts.TryGetValue(id, out var draft))
        {
            return;
        }
        var current = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues")).FirstOrDefault(item => item.Text("id") == id);
        if (current != null && current.Text("text") != draft)
        {
            Ui.Command("replaceText", new() { ["id"] = id, ["text"] = draft });
        }
        subtitleDrafts.Remove(id);
    }

    private void CommitSubtitleDrafts()
    {
        var pending = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues"))
            .Where(cue => subtitleDrafts.ContainsKey(cue.Text("id"))).ToArray();
        foreach (var cue in pending)
        {
            CommitSubtitleDraft(cue);
        }
    }

    internal void FlushSubtitleDrafts()
    {
        CommitSubtitleDrafts();
        subtitleFocus = null;
    }

    private void PickSubtitle(JsonObject cue)
    {
        var id = cue.Text("id");
        var layer = Host.State.Rows("sceneTracks").SelectMany(track => track.Rows("clips"))
            .FirstOrDefault(item => item.Text("subtitleId") == id);
        if (multi)
        {
            if (checkedCues.Remove(id))
            {
                if (layer != null)
                {
                    screen.Selection.Remove(layer.Text("id"));
                }
                return;
            }
            checkedCues.Add(id);
        }
        else
        {
            screen.Selection.Clear();
        }
        screen.SelectedCue = id;
        screen.SelectedLayer = layer?["id"]?.ToString();
        if (layer != null)
        {
            screen.SelectedTrack = layer.Text("trackId");
            screen.Selection.Add(layer.Text("id"));
        }
    }

    private void ToggleSubtitleSelection()
    {
        CommitSubtitleDrafts();
        checkedCues.Clear();
        multi = !multi;
        if (multi && screen.SelectedCue is { } selected)
        {
            checkedCues.Add(selected);
        }
        else
        {
            screen.Selection.Clear();
        }
        subtitleFocus = null;
        screen.RequestRender();
    }

    private void SubtitleRowMenu(JsonObject cue)
    {
        CommitSubtitleDrafts();
        if (!multi || !checkedCues.Contains(cue.Text("id")))
        {
            PickSubtitle(cue);
        }
        Ui.Choose("字幕工具", [
            ("复制片段", () => Shortcut(39)),
            ("在播放头粘贴片段", () => Shortcut(40)),
            ("字幕详情", () => EditCue(cue)),
            ("平移字幕", () => ShiftSubtitles(SelectedIds())),
            ("颜色标签", () => TagSubtitles(SelectedIds())),
            ("删除字幕", () => DeleteSubtitles(SelectedIds()))
        ]);
    }

    private string[] SelectedIds()
    {
        return checkedCues.Count > 0 ? checkedCues.ToArray() : screen.SelectedCue is { } id ? [id] : [];
    }

    private void SubtitleTools()
    {
        CommitSubtitleDrafts();
        var ids = SelectedIds();
        var choices = new List<(string, Action)>
        {
            ("添加字幕", AddCue), ("导入字幕", () => Host.Perform("importSubtitles")), ("自动打轴", Timing),
            ("显示时间", () => ToggleSubtitleDisplay("SubtitleListHideTimes")),
            ("显示时长", () => ToggleSubtitleDisplay("SubtitleListHideDuration"))
        };
        if (ids.Length > 0)
        {
            choices.Add(("复制片段", () => Shortcut(39)));
            choices.Add(("平移字幕", () => ShiftSubtitles(ids)));
            choices.Add(("颜色标签", () => TagSubtitles(ids)));
            choices.Add(("删除字幕", () => DeleteSubtitles(ids)));
        }
        choices.Add(("在播放头粘贴片段", () => Shortcut(40)));
        if (ids.Length > 1)
        {
            choices.Add(("合并字幕", () => Ui.Command("mergeSubtitles", new() { ["ids"] = WorkbenchData.List(ids) })));
        }
        if (screen.Cue != null)
        {
            choices.Add(("在播放头拆分字幕", () => Shortcut(17)));
        }
        Ui.Choose("字幕工具", choices);
    }

    private void ToggleSubtitleDisplay(string key)
        => Host.Perform("setSetting", new() { ["key"] = key, ["value"] = !Host.Settings.Flag(key) });

    private void ShiftSubtitles(string[] ids)
    {
        Ui.Prompt("偏移毫秒", "0", value =>
        {
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds))
            {
                throw new FormatException("请输入整数毫秒。");
            }
            Ui.Command("shiftSubtitles", new()
            {
                ["ids"] = WorkbenchData.List(ids),
                ["time"] = new EditingTimestamp(milliseconds, 1_000).Write()
            });
        });
    }

    private void TagSubtitles(string[] ids)
    {
        Ui.Choose("颜色标签", Host.State.Rows("colorTags").Select(tag => (tag.Text("name"), (Action)(() =>
            Ui.Command("tagSubtitles", new() { ["ids"] = WorkbenchData.List(ids), ["colorTagId"] = tag.Text("id") }))))
            .Prepend(("清除标签", () => Ui.Command("tagSubtitles", new() { ["ids"] = WorkbenchData.List(ids) }))));
    }

    private void DeleteSubtitles(string[] ids)
    {
        Ui.Confirm("删除字幕", () =>
        {
            Ui.Command("removeSubtitles", new() { ["ids"] = WorkbenchData.List(ids) });
            checkedCues.ExceptWith(ids);
        });
    }

    internal void EditCue(JsonObject cue)
    {
        CommitSubtitleDrafts();
        if (!multi)
        {
            PickSubtitle(cue);
        }
        new RichCueDialog(screen, cue).Show();
    }

    internal void Timing()
    {
        CommitSubtitleDrafts();
        new KoumoriTimingReview(screen, cue =>
        {
            multi = false;
            tagFilter = null;
            PickSubtitle(cue);
            screen.RequestRender();
        }).Show();
    }

    internal void Shortcut(int cmd)
    {
        CommitSubtitleDrafts();
        switch (cmd)
        {
            case 15:
                AddCue();
                break;
            case 16 when screen.Selection.Count > 0:
                Ui.Confirm("删除片段", () => Ui.Command("removeClips", new() { ["ids"] = WorkbenchData.List(screen.Selection) }));
                break;
            case 17 when screen.SelectedCue != null:
                Ui.Command("splitSubtitle", new()
                {
                    ["id"] = screen.SelectedCue,
                    ["time"] = WorkbenchData.Time(Host.PositionSeconds)
                });
                break;
            case 18 when SelectedIds().Length > 1:
                Ui.Command("mergeSubtitles", new()
                {
                    ["ids"] = WorkbenchData.List(SelectedIds())
                });
                break;
            case 39 when screen.SelectedLayer != null:
                Ui.Command("copyClips", new()
                {
                    ["id"] = screen.SelectedLayer,
                    ["ids"] = WorkbenchData.List(screen.Selection),
                    ["trackId"] = screen.SelectedTrack
                });
                break;
            case 40:
                Ui.Command("pasteClips", new()
                {
                    ["trackId"] = screen.SelectedTrack,
                    ["time"] = WorkbenchData.Time(Host.PositionSeconds)
                });
                break;
        }
    }

    internal void ClipMenu(JsonObject clip)
    {
        var previous = screen.Selection.ToArray();
        var primary = screen.SelectedLayer;
        screen.Select(clip);
        var choices = new List<(string, Action)>
        {
            ("复制片段", () => Shortcut(39)), ("粘贴片段", () => Shortcut(40)), ("删除片段", () => Shortcut(16)),
            ("动画", Scene),
            ("多选", () =>
            {
                var id = clip.Text("id");
                screen.Selection.UnionWith(previous);
                if (previous.Contains(id) && previous.Length > 1)
                {
                    screen.Selection.Remove(id);
                    screen.SelectedLayer = primary != id ? primary : screen.Selection.First();
                }
                screen.RequestRender();
            })
        };
        if (screen.Cue is { } cue)
        {
            choices.Insert(0, ("字幕详情", () => EditCue(cue)));
            choices.Add(("在播放头拆分字幕", () => Shortcut(17)));
        }
        Ui.Choose(clip.Text("name"), choices);
    }

    internal void TrackMenu(JsonObject track)
    {
        var id = track.Text("id");
        screen.SelectedTrack = id;
        var trackIds = Host.State.Rows("sceneTracks").Select(t => t.Text("id")).ToArray();
        var position = Array.IndexOf(trackIds, id);
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(i => i!.ToString()).ToHashSet() ?? trackIds.ToHashSet();
        Ui.Choose(track.Text("name"), [
            ("添加轨道", () => Ui.Prompt("轨道名称", "", name => Ui.Command("appendTrack", new() { ["name"] = name }))),
            ("重命名", () => Ui.Prompt("轨道名称", track.Text("name"), name => Ui.Command("renameTrack", new() { ["trackId"] = id, ["name"] = name }))),
            ("上移", () => Ui.Command("moveTrack", new() { ["trackId"] = id, ["index"] = Math.Max(0, position - 1) })),
            ("下移", () => Ui.Command("moveTrack", new() { ["trackId"] = id, ["index"] = Math.Min(trackIds.Length - 1, position + 1) })),
            (visible.Contains(id) ? "隐藏" : "显示", () =>
            {
                if (!visible.Remove(id))
                {
                    visible.Add(id);
                }

                Host.Perform("setVisibleTracks", new() { ["ids"] = WorkbenchData.List(visible) });
            }),
            ("粘贴片段", () => Shortcut(40)), ("添加图形", () => SceneEditor.CreateShape(screen)),
            ("删除轨道", () => Ui.Confirm("删除轨道", () => Ui.Command("removeTrack", new() { ["trackId"] = id })))
        ]);
    }

    internal void Scene() => new SceneEditor(screen).Show();

    private string StyleSection
    {
        get => screen.Preferences.GetString("style.section", "当前样式") ?? "当前样式";
        set => screen.Preferences.Edit()!.PutString("style.section", value)!.Apply();
    }

    private string EffectSection
    {
        get => screen.Preferences.GetString("effect.section", "特效编辑") ?? "特效编辑";
        set => screen.Preferences.Edit()!.PutString("effect.section", value)!.Apply();
    }

    private LinearLayout Segments(string selected, string[] titles, Action<string> select)
    {
        var container = Ui.Stack();
        container.SetPadding(Ui.Unit(8), Ui.Unit(8), Ui.Unit(8), Ui.Unit(8));
        var row = Ui.Stack(true);
        row.SetPadding(Ui.Unit(2), Ui.Unit(2), Ui.Unit(2), Ui.Unit(2));
        row.Background = Ui.Background(WorkbenchDesign.Color("formControl", Ui.Dark), 17);
        var foreground = WorkbenchDesign.Color("formForeground", Ui.Dark);
        foreach (var title in titles)
        {
            var button = Ui.Button(title, () =>
            {
                select(title);
                screen.RequestRender();
            }, title == selected);
            button.TextSize = 13;
            button.SetTextColor(foreground);
            button.Selected = title == selected;
            if (button.Selected)
            {
                button.Background = Ui.Background(WorkbenchDesign.Color("formCard", Ui.Dark), 15);
            }
            row.AddView(button, WorkbenchUi.Grow(true));
        }
        container.AddView(row, -1, Ui.Unit(32));
        return container;
    }

    private Dictionary<string, JsonObject> StyleLibrary()
    {
        var rows = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cue in Host.State.Rows("tracks").SelectMany(t => t.Rows("cues")))
        {
            var name = cue.Text("styleName");
            if (name.Length == 0 || cue["style"] == null || !names.Add(name))
            {
                continue;
            }
            var id = "project:" + cue.Text("id");
            rows[id] = new()
            {
                ["id"] = id,
                ["name"] = name,
                ["style"] = cue["style"]!.DeepClone()
            };
        }
        foreach (var style in Host.State.Rows("stylePresets"))
        {
            rows[style.Text("id")] = style;
        }
        return rows;
    }

    internal View Styles()
    {
        SynchronizeEditingProject();
        var panel = Ui.Stack();
        panel.Id = Resource.Id.styles_panel;
        panel.AddView(Segments(StyleSection, ["当前样式", "样式库", "富文本"], section => StyleSection = section), -1, Ui.Unit(49));
        if (StyleSection != "样式库")
        {
            if (screen.Cue is not { } cue)
            {
                var body = Ui.Stack();
                body.SetGravity(GravityFlags.Center);
                body.SetPadding(Ui.Unit(8), 0, Ui.Unit(8), 0);
                var secondary = WorkbenchDesign.Color("formLabel", Ui.Dark);
                body.AddView(Ui.Icon("subtitles", secondary, 54), Ui.Unit(56), Ui.Unit(52));
                var title = Ui.Label(Ui.L("请选择字幕"), 22, true);
                title.SetTextColor(WorkbenchDesign.Color("formForeground", Ui.Dark));
                title.Gravity = GravityFlags.Center;
                body.AddView(title, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Ui.Unit(17) });
                var hint = Ui.Label(Ui.L("在时间线或字幕列表中选择一个片段。"), 15);
                hint.SetTextColor(secondary);
                hint.Gravity = GravityFlags.Center;
                body.AddView(hint, -1, -2);
                panel.AddView(body, WorkbenchUi.Grow());
                return panel;
            }
            var cueId = cue.Text("id");
            if (StyleSection == "富文本")
            {
                var rich = new RichCueDialog(screen, cue, () => subtitleDrafts.GetValueOrDefault(cueId), value => subtitleDrafts[cueId] = value);
                panel.AddView(Ui.Scroll(rich.Content()), WorkbenchUi.Grow());
                return panel;
            }
            if (!styleDrafts.TryGetValue(cueId, out var draft))
            {
                draft = new();
                styleDrafts[cueId] = draft;
            }
            var presetName = StyleLibrary().Values.FirstOrDefault(row => JsonNode.DeepEquals(row["style"], cue["style"]))
                .Text("name", "自定样式");
            var editor = new CurrentStyleEditor(Ui, cue, draft, () =>
            {
                selectedPreset = null;
                StyleSection = "样式库";
                screen.RequestRender();
            }, () => Ui.Prompt("存入样式库", "", name =>
            {
                var clean = name.Trim();
                if (clean.Length == 0)
                {
                    return;
                }
                var before = Host.State.Rows("stylePresets").Select(item => item.Text("id")).ToHashSet();
                Ui.Command("saveStyle", new() { ["id"] = cueId, ["name"] = clean });
                selectedPreset = Host.State.Rows("stylePresets").FirstOrDefault(item => !before.Contains(item.Text("id")))?["id"]?.ToString();
                StyleSection = "样式库";
                screen.RequestRender();
            }));
            panel.AddView(editor.Build(presetName), WorkbenchUi.Grow());
            return panel;
        }

        var styles = StyleLibrary();
        if (selectedPreset == null || !styles.ContainsKey(selectedPreset))
        {
            selectedPreset = styles.Values.FirstOrDefault(preset => JsonNode.DeepEquals(preset["style"], screen.Cue?["style"]))?["id"]?.ToString();
        }
        var actions = Ui.Stack(true);
        actions.SetBackgroundColor(Ui.Inset);
        var import = Ui.Button("导入样式", () => Host.Perform("importStyles"));
        import.Id = Resource.Id.styles_import;
        actions.AddView(import);
        actions.AddView(new View(Ui.Activity), WorkbenchUi.Grow(true));
        var apply = Ui.Button("应用样式", () =>
        {
            var preset = styles[selectedPreset!];
            var args = new JsonObject { ["id"] = screen.SelectedCue };
            if (selectedPreset!.StartsWith("project:"))
            {
                args["style"] = preset["style"]!.DeepClone();
            }
            else
            {
                args["presetId"] = selectedPreset;
            }
            Ui.Command("applyStyle", args);
            styleDrafts.Remove(screen.SelectedCue!);
            StyleSection = "当前样式";
            screen.RequestRender();
        }, true);
        apply.Id = Resource.Id.styles_apply_preset;
        apply.Enabled = screen.Cue != null && selectedPreset != null && styles.ContainsKey(selectedPreset);
        apply.Alpha = apply.Enabled ? 1 : 0.4f;
        actions.AddView(apply);
        panel.AddView(actions, -1, Ui.Unit(47));
        panel.AddView(Ui.Separator(), -1, Ui.Unit(1));
        var libraryBody = Ui.Stack();
        panel.AddView(Ui.Scroll(libraryBody), WorkbenchUi.Grow());
        libraryBody.SetPadding(Ui.Unit(10), Ui.Unit(6), Ui.Unit(10), Ui.Unit(6));
        if (styles.Count == 0)
        {
            libraryBody.AddView(Ui.Label(Ui.L("暂无样式"), 16, true));
        }
        foreach (var group in styles.Values.GroupBy(p => p.Text("id").StartsWith("project:") ? "工程样式" : "个人样式"))
        {
            libraryBody.AddView(Ui.Label(Ui.L(group.Key), 15, true));
            var cards = new AdaptiveCards(Ui, 133, 100);
            foreach (var preset in group)
            {
                var id = preset.Text("id");
                var style = preset["style"];
                var card = Card(preset.Text("name"), style.Text("fontFamily"), selectedPreset == id, () =>
                {
                    selectedPreset = id;
                    screen.RequestRender();
                }, StyleSample(style));
                card.LongClick += (_, _) => Ui.Choose(preset.Text("name"), id.StartsWith("project:") ?
                    [("保存样式", () => Ui.Prompt("样式名称", preset.Text("name"), name => Ui.Command("saveStyle", new() { ["name"] = name, ["style"] = preset["style"]!.DeepClone() })))] :
                    [("编辑样式", () => RichCueDialog.Style(Ui, preset["style"] as JsonObject, patch =>
                    {
                        var style = preset["style"]!.DeepClone().AsObject();
                        foreach (var field in patch)
                        {
                            style[field.Key] = field.Value?.DeepClone();
                        }
                        Ui.Command("saveStyle", new() { ["presetId"] = id, ["name"] = preset.Text("name"), ["style"] = style });
                    })), ("删除", () => Ui.Confirm("删除样式", () => Ui.Command("removeStyle", new() { ["presetId"] = id })))]);
                cards.AddView(card);
            }
            libraryBody.AddView(cards);
        }
        return panel;
    }

    private View StyleSample(JsonNode? style)
    {
        var sample = screen.Cue.Text("text", Ui.L("字幕"));
        var label = Ui.Label(string.IsNullOrWhiteSpace(sample) ? Ui.L("字幕") : sample, 19);
        label.Gravity = GravityFlags.Center;
        label.SetSingleLine(true);
        label.SetTextColor(WorkbenchUi.FromCss(style.Text("colorHex"), "#FFFFFF"));
        label.Background = Ui.Background(Android.Graphics.Color.Rgb(51, 51, 51), 6);
        var weight = style.Flag("bold") ? Android.Graphics.TypefaceStyle.Bold : Android.Graphics.TypefaceStyle.Normal;
        if (style.Flag("italic"))
        {
            weight |= Android.Graphics.TypefaceStyle.Italic;
        }
        label.Typeface = Android.Graphics.Typeface.Create(style.Text("fontFamily", "sans-serif"), weight);
        if (style.Flag("underline"))
        {
            label.PaintFlags |= Android.Graphics.PaintFlags.UnderlineText;
        }
        if (style.Flag("strikethrough"))
        {
            label.PaintFlags |= Android.Graphics.PaintFlags.StrikeThruText;
        }
        if (style.Number("outlineWidth") > 0)
        {
            label.SetShadowLayer(1, 0, 0, WorkbenchUi.FromCss(style.Text("outlineColorHex"), "#000000"));
        }
        label.ImportantForAccessibility = ImportantForAccessibility.No;
        return label;
    }

    private View Card(string title, string detail, bool selected, Action press, View? preview = null)
    {
        var card = Ui.Stack();
        card.SetPadding(Ui.Unit(6), Ui.Unit(5), Ui.Unit(6), Ui.Unit(5));
        card.Background = Ui.Background(selected ? Ui.Inset : Ui.Panel);
        var header = Ui.Label(title, 16, true);
        if (selected)
        {
            header.SetTextColor(Ui.Accent);
        }
        header.SetSingleLine(true);
        if (preview != null)
        {
            card.AddView(preview, -1, Ui.Unit(42));
        }
        card.AddView(header);
        if (detail.Length > 0)
        {
            card.AddView(Ui.Label(detail, 12));
        }
        card.Focusable = true;
        card.Click += (_, _) => Ui.Run(press);
        return card;
    }

    internal View Effects()
    {
        SynchronizeEditingProject();
        var panel = Ui.Stack();
        panel.Id = Resource.Id.effects_panel;
        panel.AddView(Segments(EffectSection, ["特效编辑", "特效库", "蒙版与图形"], section => EffectSection = section), -1, Ui.Unit(49));
        var body = Ui.Stack();
        body.SetPadding(Ui.Unit(10), Ui.Unit(4), Ui.Unit(10), Ui.Unit(8));
        panel.AddView(Ui.Scroll(body), WorkbenchUi.Grow());
        if (EffectSection == "蒙版与图形")
        {
            body.AddView(Ui.Button("添加图形", () => SceneEditor.CreateShape(screen)));
            body.AddView(Ui.Button("画布", () => screen.ToggleSceneCanvas()));
            if (screen.Clip != null)
            {
                body.AddView(Ui.Button("蒙版", Scene));
            }
            return panel;
        }
        if (EffectSection == "特效编辑")
        {
            if (screen.Clip is not { } clip)
            {
                body.SetGravity(GravityFlags.Center);
                body.AddView(Ui.Label(Ui.L("请选择片段"), 16, true));
                body.AddView(Ui.Label(Ui.L("在时间线或字幕列表中选择一个片段。"), 13));
                return panel;
            }
            if (clip.Text("id") != effectLayer)
            {
                effectLayer = clip.Text("id");
                selectedEffectInstance = null;
                animation.Reset();
            }
            var cueText = screen.Cue.Text("text");
            var heading = Ui.Stack(true);
            var title = Ui.Label(string.IsNullOrWhiteSpace(cueText) ? clip.Text("name") : cueText, 17, true);
            title.SetSingleLine(true);
            heading.AddView(title, WorkbenchUi.Grow(true));
            heading.AddView(Ui.Button("打开特效库", () =>
            {
                EffectSection = "特效库";
                screen.RequestRender();
            }, symbol: "+"));
            body.AddView(heading, -1, Ui.Unit(44));
            var effects = ClipEffects(clip).ToArray();
            var selected = effects.FirstOrDefault(effect => effect.Text("id") == selectedEffectInstance);
            if (effects.Length > 0)
            {
                var target = Ui.Stack(true);
                target.AddView(Ui.Label(Ui.L("编辑对象")), WorkbenchUi.Grow(true));
                var picker = Ui.Button(selected.Text("name", "片段属性"), () =>
                {
                    var items = effects.Select(effect => (effect.Text("name"), (Action)(() => SelectInstance(effect.Text("id")))))
                        .Prepend(("片段属性", () => SelectInstance(null)));
                    Ui.Choose("编辑对象", items);
                });
                picker.Id = Resource.Id.effects_target;
                target.AddView(picker);
                body.AddView(target, -1, Ui.Unit(42));
            }
            body.AddView(Ui.Separator(), -1, Ui.Unit(1));
            if (selected != null)
            {
                var id = selected.Text("id");
                if (!effectDrafts.TryGetValue(id, out var draft))
                {
                    draft = new();
                    effectDrafts[id] = draft;
                }
                body.AddView(new EffectInstancePanel(screen, clip, selected, draft, () => EffectScript(selected, true), () =>
                {
                    effectDrafts.Remove(id);
                    SelectInstance(null);
                }).Build());
            }
            else
            {
                body.AddView(animation.Build(clip, SelectInstance), -1, -2);
            }
            return panel;
        }

        var presets = Host.State.Rows("effectPresets").ToDictionary(p => p.Text("id"));
        var clips = Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips"));
        var signatures = new HashSet<(string Name, string Source)>();
        foreach (var effect in clips.SelectMany(ClipEffects))
        {
            if (!signatures.Add((effect.Text("name"), effect.Text("source"))))
            {
                continue;
            }
            var id = "project:" + effect.Text("id");
            presets[id] = new()
            {
                ["id"] = id,
                ["name"] = effect.Text("name"),
                ["source"] = effect.Text("source")
            };
        }
        var tools = Ui.Stack(true);
        var apply = Ui.Button("应用到片段", () =>
        {
            var preset = presets[selectedEffect!];
            var clip = screen.Clip!;
            var name = preset.Text("name");
            var source = preset.Text("source");
            JsonObject? FindInstance(JsonObject selected) => ClipEffects(selected).FirstOrDefault(item =>
                item.Text("name") == name && item.Text("source") == source);
            if (FindInstance(clip) == null)
            {
                var args = new JsonObject { ["layerId"] = screen.SelectedLayer };
                if (selectedEffect!.StartsWith("project:"))
                {
                    args["name"] = name;
                    args["source"] = source;
                }
                else
                {
                    args["presetId"] = selectedEffect;
                }
                Ui.Command("applyEffect", args);
            }
            if (screen.Clip is { } updated && FindInstance(updated) is { } instance)
            {
                effectLayer = updated.Text("id");
                EffectSection = "特效编辑";
                SelectInstance(instance.Text("id"));
            }
        }, true);
        apply.Id = Resource.Id.effects_apply;
        apply.Enabled = screen.SelectedLayer != null && selectedEffect != null && presets.ContainsKey(selectedEffect);
        apply.Alpha = apply.Enabled ? 1 : 0.4f;
        tools.AddView(apply);
        tools.AddView(Ui.Button("新建脚本", () => EffectScript(null)));
        body.AddView(Ui.Strip(tools));
        if (presets.Count == 0)
        {
            body.AddView(Ui.Label(Ui.L("暂无特效"), 16, true));
        }
        var groups = presets.Values.GroupBy(p => p.Text("id").StartsWith("project:") ? 0 : p.Text("id").StartsWith("builtin:") ? 2 : 1);
        foreach (var group in groups.OrderBy(group => group.Key))
        {
            body.AddView(Ui.Label(Ui.L(new[] { "工程特效", "个人特效", "内置特效" }[group.Key]), 15, true));
            var grid = new AdaptiveCards(Ui, 132, 60);
            foreach (var preset in group)
            {
                var id = preset.Text("id");
                var card = Card(preset.Text("name"), "✧", selectedEffect == id, () =>
                {
                    selectedEffect = id;
                    screen.RequestRender();
                });
                card.LongClick += (_, _) => Ui.Choose(preset.Text("name"), id.Contains(':') ?
                    [("查看脚本", () => EffectScript(preset, true))] :
                    [("查看脚本", () => EffectScript(preset)), ("移除个人特效", () => Ui.Confirm("移除个人特效？",
                        () => Ui.Command("removeEffectPreset", new() { ["presetId"] = id })))]);
                grid.AddView(card);
            }
            body.AddView(grid);
        }
        return panel;
    }

    private IEnumerable<JsonObject> ClipEffects(JsonObject clip)
    {
        return clip["subtitleId"] is { } id
            ? Host.State.Rows("tracks").SelectMany(track => track.Rows("cues")).FirstOrDefault(cue => cue.Text("id") == id.ToString()).Rows("effects")
            : clip.Rows("effects");
    }

    private void SelectInstance(string? id)
    {
        selectedEffectInstance = id;
        screen.RequestRender();
    }

    private void EffectScript(JsonObject? preset, bool createCopy = false)
    {
        var form = new WorkbenchForm(Ui, "特效脚本", "effects_script", close: "取消", scroll: false);
        var name = new EditText(Ui.Activity)
        {
            Text = preset.Text("name"),
            Hint = Ui.L("特效名称"),
            ContentDescription = Ui.L("特效名称"),
            TextSize = 15,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions
        };
        name.SetSingleLine(true);
        form.Rows.AddView(name, -1, Ui.Unit(42));
        var source = new EditText(Ui.Activity)
        {
            Id = Resource.Id.effects_script_source,
            Text = preset.Text("source"),
            ContentDescription = Ui.L("特效 DSL 源码"),
            TextSize = 14,
            Typeface = Android.Graphics.Typeface.Monospace,
            Gravity = GravityFlags.Top | GravityFlags.Start,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagNoSuggestions
        };
        source.Background = Ui.Background(Ui.Inset, 8);
        source.SetTextColor(Ui.Foreground);
        source.SetPadding(Ui.Unit(8), Ui.Unit(8), Ui.Unit(8), Ui.Unit(8));
        form.Rows.AddView(source, new LinearLayout.LayoutParams(-1, 0, 1) { TopMargin = Ui.Unit(8) });
        var save = Ui.Button("存入特效库", () =>
        {
            var title = name.Text?.Trim() ?? "";
            var value = source.Text ?? "";
            if (title.Length == 0 || value.Length == 0)
            {
                return;
            }
            var args = new JsonObject { ["name"] = title, ["source"] = value };
            if (!createCopy && preset?["id"] is { } id)
            {
                args["presetId"] = id.DeepClone();
            }
            Ui.Command("saveEffect", args);
            form.Dismiss();
        });
        form.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        void Validate()
        {
            save.Enabled = !string.IsNullOrWhiteSpace(name.Text) && source.Length() > 0;
            save.Alpha = save.Enabled ? 1 : .45f;
        }
        name.TextChanged += (_, _) => Validate();
        source.TextChanged += (_, _) => Validate();
        Validate();
        form.Show();
    }

    internal View Assets()
    {
        var panel = Ui.Stack();
        panel.Id = Resource.Id.assets_panel;
        var controls = Ui.Stack(true);
        var listing = Ui.Stack();
        var header = Ui.Label("", 13, true);
        var scroll = Ui.Scroll(listing);
        void Draw()
        {
            var library = Host.State["assetLibrary"];
            var folders = library.Rows("folders").ToArray();
            if (folder != null && !folders.Any(f => f.Text("id") == folder))
            {
                folder = null;
            }
            var parent = folders.FirstOrDefault(f => f.Text("id") == folder);
            header.Text = parent?.Text("name") ?? Ui.L("工程素材");
            listing.RemoveAllViews();
            controls.RemoveAllViews();
            controls.AddView(Ui.Button("上一级", () =>
            {
                folder = parent?["parent"]?.ToString();
                Draw();
            }, symbol: "↑"));
            controls.AddView(Ui.Button("导入图片", () => Host.Perform("importImages", new() { ["folderId"] = folder, ["copy"] = library.Flag("copy", true) })));
            controls.AddView(Ui.Button("新建文件夹", () => Ui.Prompt("文件夹名称", "", name => Ui.Command("editAssetLibrary", new() { ["action"] = "addFolder", ["name"] = name, ["folderId"] = folder }))));
            controls.AddView(Ui.Button("列表", () =>
            {
                assetIcons = !assetIcons;
                Draw();
            }, !assetIcons, assetIcons ? "☷" : "▦"));
            controls.AddView(Ui.Button("复制到工程", () => Ui.Command("editAssetLibrary", new() { ["action"] = "setCopy", ["copy"] = !library.Flag("copy", true) }), library.Flag("copy", true)));
            ViewGroup entries = assetIcons ? new AdaptiveCards(Ui, 96, 99) : Ui.Stack();
            foreach (var entry in folders.Where(f => f["parent"]?.ToString() == folder))
            {
                var card = Card("▸ " + entry.Text("name"), "", false, () =>
                {
                    folder = entry.Text("id");
                    Draw();
                });
                card.LongClick += (_, _) => AssetMenu(entry, true, folders);
                entries.AddView(card);
            }
            foreach (var item in library.Rows("items").Where(f => f["parent"]?.ToString() == folder))
            {
                var asset = library.Rows("images").FirstOrDefault(a => a.Text("id") == item.Text("asset"));
                var tile = Ui.Stack(!assetIcons);
                tile.SetGravity(GravityFlags.Center);
                var size = Ui.Unit(assetIcons ? 64 : 26);
                tile.AddView(new AssetThumbnail(Ui, item.Text("asset"), size * 2, item.Text("name")), size, size);
                var label = Ui.Label(item.Text("name"), 12);
                label.SetSingleLine();
                label.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
                tile.AddView(label);
                if (!assetIcons && asset != null)
                {
                    tile.AddView(Ui.Label(asset.Number("uses").ToString(CultureInfo.InvariantCulture) + " ×", 11));
                }
                tile.Click += (_, _) => Ui.Run(() => AssetMenu(item, false, folders));
                entries.AddView(tile);
            }
            listing.AddView(entries);
        }
        void Refresh() => panel.Post(() =>
        {
            if (panel.IsAttachedToWindow)
            {
                Draw();
            }
        });
        panel.ViewAttachedToWindow += (_, _) => Host.Changed += Refresh;
        panel.ViewDetachedFromWindow += (_, _) => Host.Changed -= Refresh;
        panel.AddView(Ui.Strip(controls));
        panel.AddView(header);
        panel.AddView(scroll, WorkbenchUi.Grow());
        Draw();
        return panel;
    }

    private void AssetMenu(JsonObject entry, bool isFolder, JsonObject[] folders)
    {
        var id = entry.Text("id");
        var options = new List<(string, Action)>
        {
            ("重命名", () => Ui.Prompt("名称", entry.Text("name"), name => Ui.Command("editAssetLibrary", new() { ["action"] = isFolder ? "renameFolder" : "renameItem", ["id"] = id, ["name"] = name }))),
            ("移动", () => Ui.Choose("移动", folders.Where(f => f.Text("id") != id).Select(f => (f.Text("name"), (string?)f.Text("id"))).Prepend(("根目录", null)).Select(dest =>
                (dest.Item1, (Action)(() => Ui.Command("editAssetLibrary", new() { ["action"] = isFolder ? "moveFolder" : "moveItem", ["id"] = id, ["folderId"] = dest.Item2 })))))),
            ("删除", () => Ui.Confirm("删除", () => Ui.Command("editAssetLibrary", new() { ["action"] = isFolder ? "deleteFolder" : "removeItem", ["id"] = id })))
        };
        if (!isFolder)
        {
            options.Insert(0, ("添加到时间线", () => Ui.Command("editAssetLibrary", new()
            {
                ["action"] = "place",
                ["id"] = id,
                ["layerId"] = Guid.NewGuid().ToString(),
                ["trackId"] = screen.SelectedTrack,
                ["time"] = WorkbenchData.Time(Host.PositionSeconds)
            })));
            options.Add(("重新关联图片", () => Host.Perform("relinkImage", new() { ["assetId"] = entry.Text("asset") })));
        }
        Ui.Choose(entry.Text("name"), options);
    }
}
