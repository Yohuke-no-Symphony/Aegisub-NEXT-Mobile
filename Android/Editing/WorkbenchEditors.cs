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
    private bool multi;
    private bool assetIcons = true;
    private string? tagFilter;

    internal View Subtitles()
    {
        var column = Ui.Stack();
        var tools = Ui.Stack(true);
        var track = screen.Track;
        tools.AddView(Ui.Button(track?.Text("name") ?? "轨道", () => Ui.Choose("轨道", Host.State.Rows("tracks").Select(t =>
            (t.Text("name"), (Action)(() =>
            {
                screen.SelectedTrack = t.Text("id");
                checkedCues.Clear();
                screen.RequestRender();
            }))))));
        tools.AddView(Ui.Button("添加字幕", AddCue, symbol: "＋"));
        tools.AddView(Ui.Button("多选", () =>
        {
            multi = !multi;
            checkedCues.Clear();
            screen.RequestRender();
        }, multi, "☑"));
        tools.AddView(Ui.Button("颜色标签筛选", () =>
        {
            var options = Host.State.Rows("colorTags").Select(t => (t.Text("name"), (Action)(() =>
            {
                tagFilter = t.Text("id");
                screen.RequestRender();
            }))).ToList();
            options.Insert(0, ("所有字幕", () =>
            {
                tagFilter = null;
                screen.RequestRender();
            }
            ));
            options.Insert(1, ("未标记", () =>
            {
                tagFilter = "";
                screen.RequestRender();
            }
            ));
            Ui.Choose("颜色标签筛选", options);
        }, tagFilter != null, "≡"));
        tools.AddView(Ui.Button("字幕详情", () =>
        {
            if (screen.Cue is { } selected)
            {
                EditCue(selected);
            }
        }, symbol: "✎"));
        tools.AddView(Ui.Button("字幕工具", SubtitleTools, symbol: "⋯"));
        column.AddView(Ui.Strip(tools), -1, Ui.Unit(40));
        var cues = track.Rows("cues").Where(c => tagFilter == null || c.Text("colorTagId") == tagFilter).ToArray();
        if (cues.Length == 0)
        {
            var empty = Ui.Stack();
            empty.SetGravity(GravityFlags.Center);
            empty.AddView(Ui.Label(Ui.L(tagFilter == null ? "暂无字幕" : "没有符合筛选条件的字幕"), 17, true));
            empty.AddView(Ui.Button(tagFilter == null ? "添加字幕" : "显示全部字幕", () =>
            {
                if (tagFilter == null)
                {
                    AddCue();
                }
                else
                {
                    tagFilter = null;
                    screen.RequestRender();
                }
            }, true));
            column.AddView(empty, WorkbenchUi.Grow());
            return column;
        }
        var list = new ListView(Ui.Activity) { DividerHeight = 1, CacheColorHint = Android.Graphics.Color.Transparent };
        list.Adapter = new SubtitleRowsAdapter(Ui, cues, checkedCues, screen.SelectedCue);
        void Select(int position, bool edit)
        {
            var cue = cues[position];
            if (multi && !edit)
            {
                var id = cue.Text("id");
                if (!checkedCues.Add(id))
                {
                    checkedCues.Remove(id);
                }
                ((SubtitleRowsAdapter)list.Adapter!).NotifyDataSetChanged();
                return;
            }
            var clip = Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips")).FirstOrDefault(c => c.Text("subtitleId") == cue.Text("id"));
            if (clip != null)
            {
                screen.Select(clip, true);
            }
            EditCue(cue);
        }
        list.ItemClick += (_, e) => Ui.Run(() => Select(e.Position, false));
        list.ItemLongClick += (_, e) =>
        {
            Ui.Run(() => Select(e.Position, true));
            e.Handled = true;
        };
        column.AddView(list, WorkbenchUi.Grow());
        return column;
    }

    private void AddCue()
    {
        var from = Host.PositionSeconds;
        Ui.Fields("添加字幕", [("开始", WorkbenchData.Clock(from)), ("结束", WorkbenchData.Clock(from + 2)), ("正文", "")], v =>
            Ui.Command("appendCue", new()
            {
                ["trackId"] = screen.Track?["id"]?.ToString(),
                ["text"] = v[2],
                ["start"] = WorkbenchData.Time(WorkbenchData.ParseTime(v[0])),
                ["end"] = WorkbenchData.Time(WorkbenchData.ParseTime(v[1]))
            }));
    }

    private string[] SelectedIds()
    {
        return checkedCues.Count > 0 ? checkedCues.ToArray() : screen.SelectedCue is { } id ? [id] : [];
    }

    private void SubtitleTools()
    {
        var ids = SelectedIds();
        var choices = new List<(string, Action)> { ("添加字幕", AddCue), ("导入字幕", () => Host.Perform("importSubtitles")), ("自动打轴", Timing) };
        if (ids.Length > 0)
        {
            choices.Add(("平移字幕", () => Ui.Prompt("偏移毫秒", "0", v => Ui.Command("shiftSubtitles",
                new()
                {
                    ["ids"] = WorkbenchData.List(ids),
                    ["time"] = WorkbenchData.Time(long.Parse(v) / 1000d)
                }))));
            choices.Add(("颜色标签", () => Ui.Choose("颜色标签", Host.State.Rows("colorTags").Select(t =>
                (t.Text("name"), (Action)(() => Ui.Command("tagSubtitles", new() { ["ids"] = WorkbenchData.List(ids), ["colorTagId"] = t.Text("id") }))))
                .Append(("清除", () => Ui.Command("tagSubtitles", new() { ["ids"] = WorkbenchData.List(ids) }))))));
            choices.Add(("删除字幕", () => Ui.Confirm("删除字幕", () => Ui.Command("removeSubtitles", new() { ["ids"] = WorkbenchData.List(ids) }))));
        }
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

    internal void EditCue(JsonObject cue) => new RichCueDialog(screen, cue).Show();

    internal void Timing()
    {
        var candidates = Host.State.Rows("timingCandidates").ToArray();
        if (candidates.Length == 0)
        {
            Ui.Choose("自动打轴", [("分析当前音轨", () => Host.Perform("analyzeTiming"))]);
            return;
        }
        var chosen = Enumerable.Repeat(true, candidates.Length).ToArray();
        var intervals = candidates.Select(c => (Start: c["start"].Seconds(), End: c["end"].Seconds())).ToArray();
        var projectId = Host.State.Text("id");
        var trackId = screen.SelectedTrack;
        var panel = Ui.Stack();
        foreach (var (candidate, i) in candidates.Select((c, i) => (c, i)))
        {
            var row = Ui.Stack(true);
            var check = new CheckBox(Ui.Activity) { Checked = true };
            void RefreshTime() => check.Text = WorkbenchData.Clock(intervals[i].Start) + " – " + WorkbenchData.Clock(intervals[i].End);
            RefreshTime();
            check.CheckedChange += (_, e) => chosen[i] = e.IsChecked;
            row.AddView(check, WorkbenchUi.Grow(true));
            row.AddView(Ui.Button("编辑", () => Ui.Fields("起止时间", [("开始", WorkbenchData.Clock(intervals[i].Start)), ("结束", WorkbenchData.Clock(intervals[i].End))], values =>
            {
                var start = WorkbenchData.ParseTime(values[0]);
                var end = WorkbenchData.ParseTime(values[1]);
                if (end <= start)
                {
                    throw new ArgumentOutOfRangeException(Ui.L("结束"));
                }
                intervals[i] = (start, end);
                RefreshTime();
            }), symbol: "✎"));
            row.AddView(Ui.Button("试听", () => Host.Perform("audition", new() { ["start"] = intervals[i].Start, ["end"] = intervals[i].End }), symbol: "♫"));
            panel.AddView(row);
        }
        new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L("自动打轴"))!.SetView(Ui.Scroll(panel))!.SetPositiveButton(Ui.L("应用"), (_, _) =>
            Ui.Run(() => Host.Perform("applyTiming", new()
            {
                ["projectId"] = projectId,
                ["trackId"] = trackId,
                ["intervals"] = new JsonArray(intervals.Where((_, i) => chosen[i]).Select(v => (JsonNode?)new JsonObject { ["start"] = v.Start, ["end"] = v.End }).ToArray()),
                ["indices"] = new JsonArray(chosen.Select((yes, i) => (yes, i)).Where(p => p.yes).Select(p => (JsonNode?)JsonValue.Create(p.i)).ToArray())
            })))!.SetNegativeButton(Ui.L("取消"), (_, _) =>
            {
            })!.Show();
    }

    internal void Shortcut(int cmd)
    {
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
        var row = Ui.Stack(true);
        row.SetPadding(Ui.Unit(6), Ui.Unit(6), Ui.Unit(6), Ui.Unit(6));
        foreach (var title in titles)
        {
            var button = Ui.Button(title, () =>
            {
                select(title);
                screen.RequestRender();
            }, title == selected);
            button.Background = Ui.Background(title == selected ? Ui.Panel : Ui.Inset, title == selected);
            row.AddView(button, WorkbenchUi.Grow(true));
        }
        return row;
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
        var panel = Ui.Stack();
        panel.AddView(Segments(StyleSection, ["当前样式", "样式库", "富文本"], section => StyleSection = section), -1, Ui.Unit(49));
        var body = Ui.Stack();
        body.SetPadding(Ui.Unit(10), Ui.Unit(6), Ui.Unit(10), Ui.Unit(6));
        panel.AddView(Ui.Scroll(body), WorkbenchUi.Grow());
        if (StyleSection != "样式库")
        {
            if (screen.Cue is not { } cue)
            {
                body.AddView(Ui.Label(Ui.L("请选择字幕"), 16, true));
                return panel;
            }
            body.AddView(Ui.Label(cue.Text("text"), 19, true));
            if (StyleSection == "富文本")
            {
                body.AddView(Ui.Button("编辑富文本", () => EditCue(cue)));
                return panel;
            }
            body.AddView(Ui.Label(cue.Text("styleName"), 16));
            body.AddView(Ui.Button("文字格式", () => RichCueDialog.Style(Ui, cue["style"] as JsonObject, patch =>
                Ui.Command("applyStyle", new()
                {
                    ["id"] = cue.Text("id"),
                    ["style"] = patch
                }))));
            body.AddView(Ui.Button("保存样式", () => Ui.Prompt("样式名称", cue.Text("styleName"), name =>
                Ui.Command("saveStyle", new()
                {
                    ["id"] = cue.Text("id"),
                    ["name"] = name
                }))));
            return panel;
        }

        var styles = StyleLibrary();
        var actions = Ui.Stack(true);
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
        }, true);
        apply.Enabled = screen.Cue != null && selectedPreset != null && styles.ContainsKey(selectedPreset);
        apply.Alpha = apply.Enabled ? 1 : 0.4f;
        actions.AddView(apply);
        actions.AddView(Ui.Button("导入样式", () => Host.Perform("importStyles")));
        body.AddView(Ui.Strip(actions));
        foreach (var group in styles.Values.GroupBy(p => p.Text("id").StartsWith("project:") ? "工程样式" : "个人样式"))
        {
            body.AddView(Ui.Label(Ui.L(group.Key), 15, true));
            var cards = new AdaptiveCards(Ui, 133, 64);
            foreach (var preset in group)
            {
                var id = preset.Text("id");
                var card = Card(preset.Text("name"), preset["style"].Text("fontFamily"), selectedPreset == id, () =>
                {
                    selectedPreset = id;
                    screen.RequestRender();
                });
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
            body.AddView(cards);
        }
        return panel;
    }

    private View Card(string title, string detail, bool selected, Action press)
    {
        var card = Ui.Stack();
        card.SetPadding(Ui.Unit(6), Ui.Unit(5), Ui.Unit(6), Ui.Unit(5));
        card.Background = Ui.Background(selected ? Ui.Inset : Ui.Panel);
        var header = Ui.Label(title, 16, true);
        if (selected)
        {
            header.SetTextColor(Ui.Accent);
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
        var panel = Ui.Stack();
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
            if (screen.Clip == null)
            {
                body.AddView(Ui.Label(Ui.L("选择片段"), 16, true));
                return panel;
            }
            body.AddView(Ui.Label(screen.Clip.Text("name"), 17, true));
            body.AddView(Ui.Button("动画", Scene));
            foreach (var effect in screen.Clip.Rows("effects"))
            {
                body.AddView(Card(effect.Text("name"), WorkbenchData.Clock(effect["start"].Seconds()) + " – " + WorkbenchData.Clock(effect["end"].Seconds()),
                    false, () => EffectInstance(effect)));
            }
            return panel;
        }

        var presets = Host.State.Rows("effectPresets").ToDictionary(p => p.Text("id"));
        var names = presets.Values.Select(p => p.Text("name")).ToHashSet();
        var clips = Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips"));
        foreach (var effect in clips.SelectMany(c => c.Rows("effects")))
        {
            if (!names.Add(effect.Text("name")))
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
            var args = new JsonObject { ["layerId"] = screen.SelectedLayer };
            if (selectedEffect!.StartsWith("project:"))
            {
                args["name"] = preset.Text("name");
                args["source"] = preset.Text("source");
            }
            else
            {
                args["presetId"] = selectedEffect;
            }
            Ui.Command("applyEffect", args);
        }, true);
        apply.Enabled = screen.SelectedLayer != null && selectedEffect != null && presets.ContainsKey(selectedEffect);
        apply.Alpha = apply.Enabled ? 1 : 0.4f;
        tools.AddView(apply);
        tools.AddView(Ui.Button("新建脚本", () => EffectScript(null)));
        body.AddView(Ui.Strip(tools));
        foreach (var group in presets.Values.GroupBy(p => p.Text("id").StartsWith("builtin:") ? "内置特效" : p.Text("id").StartsWith("project:") ? "工程特效" : "个人特效"))
        {
            body.AddView(Ui.Label(Ui.L(group.Key), 15, true));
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
                    [("查看脚本", () => EffectScript(preset))] :
                    [("编辑脚本", () => EffectScript(preset)), ("删除", () => Ui.Confirm("删除", () => Ui.Command("removeEffectPreset", new() { ["presetId"] = id })))]);
                grid.AddView(card);
            }
            body.AddView(grid);
        }
        return panel;
    }

    private void EffectScript(JsonObject? preset)
    {
        Ui.Fields("编辑脚本", [("名称", preset.Text("name")), ("脚本", preset.Text("source"))], values =>
        {
            var args = new JsonObject { ["name"] = values[0], ["source"] = values[1] };
            if (preset != null && !preset.Text("id").Contains(':'))
            {
                args["presetId"] = preset.Text("id");
            }
            Ui.Command("saveEffect", args);
        });
    }

    private void EffectInstance(JsonObject effect)
    {
        var id = effect.Text("id");
        JsonObject Args() => new()
        {
            ["layerId"] = screen.SelectedLayer,
            ["effectId"] = id
        };
        var options = new List<(string, Action)>
        {
            ("启用", () =>
            {
                var args = Args();
                args["isEnabled"] = !effect.Flag("isEnabled");
                Ui.Command("updateEffect", args);
            }),
            ("起止时间", () => Ui.Fields("起止时间", [("开始", WorkbenchData.Clock(effect["start"].Seconds())), ("结束", WorkbenchData.Clock(effect["end"].Seconds()))], v =>
            {
                var args = Args();
args["start"] = WorkbenchData.Time(WorkbenchData.ParseTime(v[0]));
args["end"] = WorkbenchData.Time(WorkbenchData.ParseTime(v[1]));
                Ui.Command("updateEffect", args);
            })),
            ("删除", () => Ui.Command("removeEffect", Args()))
        };
        foreach (var param in effect.Rows("parameters"))
        {
            var key = param.Text("key");
            options.Add((key, () => Ui.Prompt(key, param.Text("value"), v =>
            {
                var value = param["value"];
                JsonNode? parsed = value?.GetValueKind() == System.Text.Json.JsonValueKind.String ? JsonValue.Create(v) : JsonNode.Parse(v);
                var args = Args();
                args["parameters"] = new JsonObject { [key] = parsed };
                Ui.Command("updateEffect", args);
            })));
        }
        Ui.Choose(effect.Text("name"), options);
    }

    internal View Assets()
    {
        var panel = Ui.Stack();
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
