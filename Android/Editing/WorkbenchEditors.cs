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
    private readonly ProjectAssetBrowserState assetBrowser = new();
    private string? selectedPreset;
    private string? styleSelectionCue;
    private string? selectedEffect;
    private string? selectedEffectInstance;
    private string? effectLayer;
    private readonly SceneAnimationPanel animation = new(screen);
    private readonly Dictionary<string, JsonObject> effectDrafts = new(StringComparer.Ordinal);
    private bool multi;
    private string? tagFilter;
    private string? subtitleProject;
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
        tools.AddView(Ui.Button(track?.Text("name") ?? "字幕轨道", () =>
        {
            var choices = Host.State.Rows("tracks").Select(item => (item.Text("name"), (Action)(() =>
            {
                CommitSubtitleDrafts();
                screen.SelectedTrack = item.Text("id");
                screen.SelectedLayer = screen.SelectedCue = null;
                screen.Selection.Clear();
                subtitleFocus = null;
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
            if (PrimarySubtitle(SelectedSubtitles()) is { } selected)
            {
                EditCue(selected);
            }
        }, symbol: "✎");
        details.Enabled = SelectedSubtitles().Any();
        tools.AddView(details);
        var subtitleTools = Ui.Button("字幕工具", SubtitleTools, symbol: "⋯");
        subtitleTools.Id = Resource.Id.subtitles_tools;
        tools.AddView(subtitleTools);
        var toolbar = new FrameLayout(Ui.Activity);
        toolbar.SetBackgroundColor(Ui.Inset);
        toolbar.AddView(Ui.Strip(tools), -1, -1);
        toolbar.AddView(Ui.Separator(), new FrameLayout.LayoutParams(-1, 1, GravityFlags.Bottom));
        column.AddView(toolbar, -1, Ui.Unit(42));
        var cues = VisibleSubtitles().ToArray();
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
        var layersByCue = cues.ToDictionary(cue => cue.Text("id"), cue => cue.Text("layerId"));
        var adapter = new SubtitleRowsAdapter(Ui, cues, id => multi ? screen.Selection.Contains(layersByCue[id]) : screen.SelectedCue == id, multi,
            !Host.Settings.Flag("SubtitleListHideTimes"), !Host.Settings.Flag("SubtitleListHideDuration"),
            id => subtitleDrafts.GetValueOrDefault(id), cue =>
            {
                PickSubtitle(cue);
                details.Enabled = SelectedSubtitles().Any();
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
            screen.Selection.Clear();
            screen.RequestRender();
        }
    }

    private void AddCue()
    {
        if (AppendCue(screen.Track?["id"]?.ToString(), EditingTimestamp.FromSeconds(Host.PositionSeconds)) is { } added)
        {
            tagFilter = null;
            multi = false;
            PickSubtitle(added);
            subtitleFocus = added.Text("id");
            screen.RequestRender();
        }
    }

    private JsonObject? AppendCue(string? trackId, EditingTimestamp start)
    {
        CommitSubtitleDrafts();
        var target = trackId ?? Host.State.Rows("tracks").FirstOrDefault()?.Text("id");
        var before = TrackCues().Select(cue => cue.Text("id")).ToHashSet();
        var result = Ui.Command("appendCue", new()
        {
            ["trackId"] = target,
            ["text"] = "",
            ["start"] = start.Write()
        });
        return result.Flag("clipEditRejected") ? null : TrackCues().FirstOrDefault(cue => !before.Contains(cue.Text("id")));

        IEnumerable<JsonObject> TrackCues() => Host.State.Rows("tracks")
            .FirstOrDefault(track => track.Text("id") == target).Rows("cues");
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
        var layer = cue.Text("layerId");
        var seek = multi || screen.SelectedCue != id;
        if (multi && screen.Selection.Remove(layer))
        {
            if (screen.SelectedCue == id)
            {
                var remaining = SelectedSubtitles().FirstOrDefault();
                screen.SelectedCue = remaining?["id"]?.ToString();
                screen.SelectedLayer = remaining?["layerId"]?.ToString();
                screen.CenterSelectedSubtitleOnReturn();
            }
            return;
        }
        if (!multi)
        {
            screen.Selection.Clear();
        }
        screen.SelectedCue = id;
        screen.SelectedLayer = layer;
        screen.SelectedTrack = screen.Track?.Text("id");
        screen.Selection.Add(layer);
        screen.CenterSelectedSubtitleOnReturn();
        if (seek)
        {
            Host.Seek(cue["start"].Seconds());
        }
    }

    private void ToggleSubtitleSelection()
    {
        CommitSubtitleDrafts();
        multi = !multi;
        if (!multi)
        {
            screen.Selection.Clear();
            if (screen.SelectedLayer is { } primary)
            {
                screen.Selection.Add(primary);
            }
        }
        subtitleFocus = null;
        screen.RequestRender();
    }

    private void SubtitleRowMenu(JsonObject cue)
    {
        CommitSubtitleDrafts();
        var selected = SelectedSubtitles().ToArray();
        var included = selected.Any(row => row.Text("id") == cue.Text("id"));
        var rows = included ? selected : [cue];
        var ids = rows.Select(row => row.Text("id")).ToArray();
        EditingActionMenu.Show(Ui, "字幕工具", [
            ("复制片段", () => CopySubtitleRows(rows)),
            ("在播放头粘贴片段", CanPaste(screen.Track?.Text("id")) ? () => PasteClips(screen.Track?.Text("id")) : null),
            ("字幕详情", () => EditCue(cue)),
            ("平移字幕", () => ShiftSubtitles(ids)),
            ("颜色标签", () => TagSubtitles(ids)),
            ("删除字幕", () => DeleteSubtitles(ids))
        ]);
    }

    private IEnumerable<JsonObject> VisibleSubtitles() =>
        screen.Track.Rows("cues").Where(cue => tagFilter == null || cue.Text("colorTagId") == tagFilter);

    private IEnumerable<JsonObject> SelectedSubtitles() => VisibleSubtitles()
        .Where(cue => multi ? screen.Selection.Contains(cue.Text("layerId")) : cue.Text("id") == screen.SelectedCue);

    private string[] SelectedIds() => SelectedSubtitles().Select(cue => cue.Text("id")).ToArray();

    private JsonObject? PrimarySubtitle(IEnumerable<JsonObject> cues) =>
        cues.FirstOrDefault(cue => cue.Text("id") == screen.SelectedCue) ?? cues.FirstOrDefault();

    private void SubtitleTools()
    {
        CommitSubtitleDrafts();
        var rows = SelectedSubtitles().ToArray();
        var ids = rows.Select(row => row.Text("id")).ToArray();
        var track = screen.Track?.Text("id");
        var selected = PrimarySubtitle(rows);
        var choices = new List<(string, Action?)>
        {
            ("添加字幕", AddCue), ("导入字幕", () => Host.Perform("importSubtitles")), ("自动打轴", Timing),
            ("删除字幕", ids.Length > 0 ? () => DeleteSubtitles(ids) : null),
            ("在播放头拆分字幕", ids.Length == 1 ? () => SplitSubtitle(ids[0]) : null),
            ("合并字幕", ids.Length > 1 ? () => Ui.Command("mergeSubtitles", new() { ["ids"] = WorkbenchData.List(ids) }) : null),
            ("字幕详情", selected != null ? () => EditCue(selected) : null),
            ("显示时间", () => ToggleSubtitleDisplay("SubtitleListHideTimes")),
            ("显示时长", () => ToggleSubtitleDisplay("SubtitleListHideDuration")),
            ("全选可见字幕", VisibleSubtitles().Any() ? SelectVisibleSubtitles : null),
            ("复制片段", ids.Length > 0 ? () => CopySubtitleRows(rows) : null),
            ("在播放头粘贴片段", CanPaste(track) ? () => PasteClips(track) : null),
            ("平移字幕", ids.Length > 0 ? () => ShiftSubtitles(ids) : null),
            ("颜色标签", ids.Length > 0 ? () => TagSubtitles(ids) : null)
        };
        EditingActionMenu.Show(Ui, "字幕工具", choices);
    }

    private void SelectVisibleSubtitles()
    {
        CommitSubtitleDrafts();
        var visible = VisibleSubtitles().ToArray();
        if (visible.Length == 0)
        {
            return;
        }
        var primary = PrimarySubtitle(visible)!;
        multi = true;
        subtitleFocus = null;
        screen.SelectedCue = primary.Text("id");
        screen.SelectedLayer = primary.Text("layerId");
        screen.SelectedTrack = screen.Track?.Text("id");
        screen.Selection.Clear();
        screen.Selection.UnionWith(visible.Select(cue => cue.Text("layerId")));
        screen.CenterSelectedSubtitleOnReturn();
        screen.RequestRender();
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
        var project = Host.State.Text("id");
        var layers = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues"))
            .Where(cue => ids.Contains(cue.Text("id"))).Select(cue => cue.Text("layerId")).ToArray();
        Ui.Confirm("删除字幕", () =>
        {
            if (Host.State.Text("id") != project)
            {
                return;
            }
            Ui.Command("removeSubtitles", new() { ["ids"] = WorkbenchData.List(ids) });
            ClearRemovedClipSelection(layers);
        });
    }

    internal void EditCue(JsonObject cue)
    {
        CommitSubtitleDrafts();
        if (!multi)
        {
            PickSubtitle(cue);
        }
        var id = cue.Text("id");
        new RichCueDialog(screen, cue, () => subtitleDrafts.GetValueOrDefault(id), value => subtitleDrafts[id] = value).Show();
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
                DeleteClips(screen.Selection.ToArray());
                break;
            case 17 when screen.Selection.Count == 1 && screen.SelectedCue is { } cue:
                SplitSubtitle(cue);
                break;
            case 18 when SelectedIds().Length > 1:
                Ui.Command("mergeSubtitles", new()
                {
                    ["ids"] = WorkbenchData.List(SelectedIds())
                });
                break;
            case 39 when screen.SelectedLayer is { } primary && screen.Selection.Contains(primary):
                CopyClips(screen.Selection, primary, screen.SelectedTrack);
                break;
            case 40 when CanPaste(screen.SelectedTrack):
                PasteClips(screen.SelectedTrack);
                break;
        }
    }

    private void SplitSubtitle(string cue)
    {
        Ui.Command("splitSubtitle", new()
        {
            ["id"] = cue,
            ["time"] = WorkbenchData.Time(Host.PositionSeconds)
        });
    }

    private void CopySubtitleRows(JsonObject[] rows)
    {
        var primary = PrimarySubtitle(rows)!;
        CopyClips(rows.Select(row => row.Text("layerId")), primary.Text("layerId"), screen.Track?.Text("id"));
    }

    private void CopyClips(IEnumerable<string> ids, string primary, string? track)
    {
        Ui.Command("copyClips", new()
        {
            ["id"] = primary,
            ["ids"] = WorkbenchData.List(ids),
            ["trackId"] = track
        });
    }

    private bool CanPaste(string? track) =>
        Host.CanPasteClips && track is not null && Host.State.Rows("sceneTracks").Any(row => row.Text("id") == track);

    private void PasteClips(string? track)
    {
        CommitSubtitleDrafts();
        if (!CanPaste(track))
        {
            return;
        }
        var response = Ui.Command("pasteClips", new()
        {
            ["trackId"] = track,
            ["time"] = WorkbenchData.Time(Host.PositionSeconds)
        });
        if (response["pastedClips"] is not JsonObject pasted ||
            pasted["layerIds"] is not JsonArray layers ||
            FindClip(pasted.Text("primaryId")) is not { } primary)
        {
            return;
        }
        screen.Select(primary);
        screen.Selection.UnionWith(layers.Select(layer => layer!.ToString()));
        tagFilter = null;
        subtitleFocus = null;
        multi = SelectedSubtitlesForTrack().Count() > 1;
    }

    private IEnumerable<JsonObject> SelectedSubtitlesForTrack() =>
        VisibleSubtitles().Where(cue => screen.Selection.Contains(cue.Text("layerId")));

    private JsonObject? FindClip(string id) => Host.State.Rows("sceneTracks").SelectMany(track => track.Rows("clips"))
        .FirstOrDefault(clip => clip.Text("id") == id);

    private void DeleteClips(string[] ids)
    {
        var project = Host.State.Text("id");
        Ui.Confirm("删除片段", () =>
        {
            if (Host.State.Text("id") != project)
            {
                return;
            }
            Ui.Command("removeClips", new() { ["ids"] = WorkbenchData.List(ids) });
            ClearRemovedClipSelection(ids);
        });
    }

    private void ClearRemovedClipSelection(string[] ids)
    {
        screen.Selection.ExceptWith(ids);
        if (screen.SelectedLayer is { } primary && ids.Contains(primary))
        {
            var next = Host.State.Rows("sceneTracks").SelectMany(track => track.Rows("clips"))
                .FirstOrDefault(clip => screen.Selection.Contains(clip.Text("id")));
            screen.SelectedLayer = next?["id"]?.ToString();
            screen.SelectedCue = next?["subtitleId"]?.ToString();
            screen.SelectedTrack = next?["trackId"]?.ToString() ?? screen.SelectedTrack;
        }
        screen.RequestRender();
    }

    internal void ClipMenu(JsonObject clip)
    {
        CommitSubtitleDrafts();
        var id = clip.Text("id");
        var track = clip.Text("trackId");
        var included = screen.Selection.Contains(id);
        var group = included ? screen.Selection.ToArray() : [id];
        var primary = screen.SelectedLayer is { } current && group.Contains(current) ? current : id;
        var reference = included ? screen.SelectedTrack : track;
        var choices = new List<(string, Action?)>
        {
            ("复制片段", () => CopyClips(group, primary, reference)),
            ("在播放头粘贴片段", CanPaste(track) ? () => PasteClips(track) : null),
            (included ? "从片段选择中移除" : "加入片段选择",
                !included || group.Length > 1 ? () => ToggleClipSelection(clip) : null),
            ("删除片段", () => DeleteClips(group)),
            ("动画", () =>
            {
                screen.Select(clip);
                Scene();
            })
        };
        if (clip["subtitleId"] is { } subtitle)
        {
            var cue = Host.State.Rows("tracks").SelectMany(row => row.Rows("cues"))
                .FirstOrDefault(row => row.Text("id") == subtitle.ToString());
            if (cue != null)
            {
                choices.Add(("字幕详情", () =>
                {
                    screen.Select(clip);
                    EditCue(cue);
                }));
                choices.Add(("在播放头拆分字幕", group.Length == 1 ? () => SplitSubtitle(cue.Text("id")) : null));
            }
        }
        EditingActionMenu.Show(Ui, clip.Text("name"), choices);
    }

    private void ToggleClipSelection(JsonObject clip)
    {
        var id = clip.Text("id");
        var updated = screen.Selection.ToHashSet();
        if (updated.Remove(id))
        {
            if (screen.SelectedLayer == id &&
                Host.State.Rows("sceneTracks").SelectMany(track => track.Rows("clips"))
                    .FirstOrDefault(item => updated.Contains(item.Text("id"))) is { } next)
            {
                screen.Select(next);
            }
        }
        else
        {
            updated.Add(id);
            screen.Select(clip);
        }
        screen.Selection.Clear();
        screen.Selection.UnionWith(updated);
        multi = SelectedSubtitlesForTrack().Count() > 1;
        screen.RequestRender();
    }

    internal void TrackMenu(JsonObject track, EditingTimestamp? creationTime = null)
    {
        var id = track.Text("id");
        var trackIds = Host.State.Rows("sceneTracks").Select(t => t.Text("id")).ToArray();
        var position = Array.IndexOf(trackIds, id);
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(i => i!.ToString()).ToHashSet() ?? trackIds.ToHashSet();
        List<(string Label, Action? Select)> choices = [
            ("轨道改名", () => Ui.Prompt("轨道名称", track.Text("name"), name => Ui.Command("renameTrack", new() { ["trackId"] = id, ["name"] = name }))),
            ("轨道上移", position > 0 ? () => Ui.Command("moveTrack", new() { ["trackId"] = id, ["index"] = position - 1 }) : null),
            ("轨道下移", position >= 0 && position + 1 < trackIds.Length ? () => Ui.Command("moveTrack", new() { ["trackId"] = id, ["index"] = position + 1 }) : null),
            (visible.Contains(id) ? "禁用轨道" : "启用轨道", () =>
            {
                if (!visible.Remove(id))
                {
                    visible.Add(id);
                }

                Host.Perform("setVisibleTracks", new() { ["ids"] = WorkbenchData.List(visible) });
            }),
            ("删除轨道", Delete),
            ("在播放头粘贴片段", CanPaste(id) ? () => PasteClips(id) : null),
            ("添加轨道", () => Ui.Prompt("轨道名称", "", name => Ui.Command("appendTrack", new() { ["name"] = name }))),
            ("添加图形", () =>
            {
                screen.SelectedTrack = id;
                SceneEditor.CreateShape(screen);
            })
        ];
        if (creationTime is { } start)
        {
            var projectId = Host.State.Text("id");
            choices.Insert(0, ("创建字幕片段", () =>
            {
                if (Host.State.Text("id") == projectId && Host.State.Rows("tracks").Any(item => item.Text("id") == id) &&
                    AppendCue(id, start) is { } added &&
                    Host.State.Rows("sceneTracks").FirstOrDefault(item => item.Text("id") == id).Rows("clips")
                        .FirstOrDefault(clip => clip.Text("id") == added.Text("layerId")) is { } clip)
                {
                    var seek = Host.Settings.At("TimelineAutoSeekEnabled")?.GetValue<bool>() ?? true;
                    screen.Select(clip, seek);
                }
            }));
        }
        EditingActionMenu.Show(Ui, track.Text("name"), choices);

        void Delete()
        {
            void Remove() => Ui.Command("removeTrack", new() { ["trackId"] = id });
            if (track.Rows("clips").Any())
            {
                Ui.Confirm("删除轨道", Remove);
            }
            else
            {
                Remove();
            }
        }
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
        row.Background = Ui.Background(WorkbenchDesign.Color("segmentedControl", Ui.Dark), 17);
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
                button.Background = Ui.Background(WorkbenchDesign.Color("segmentedSelection", Ui.Dark), 15);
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
        if (styleSelectionCue != screen.SelectedCue)
        {
            styleSelectionCue = screen.SelectedCue;
            selectedPreset = null;
        }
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
        if ((selectedPreset == null || !styles.ContainsKey(selectedPreset)) && screen.Cue is { } selectedCue)
        {
            var matching = styles.Values.Where(preset => JsonNode.DeepEquals(preset["style"], selectedCue["style"])).ToArray();
            selectedPreset = (matching.FirstOrDefault(preset => preset.Text("name") == selectedCue.Text("styleName")) ?? matching.FirstOrDefault())?["id"]?.ToString();
        }
        var import = Ui.Button("导入样式", () => Host.Perform("importStyles"));
        import.Id = Resource.Id.styles_import;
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
        panel.AddView(new WorkbenchAdaptiveActions(Ui, import, apply), -1, -2);
        panel.AddView(Ui.Separator(), -1, Ui.Unit(1));
        var libraryBody = Ui.Stack();
        if (styles.Count == 0)
        {
            libraryBody.SetGravity(GravityFlags.Center);
            libraryBody.AddView(Ui.Icon("styles", Ui.Secondary, 48), Ui.Unit(54), Ui.Unit(48));
            var empty = Ui.Label(Ui.L("暂无样式"), 22, true);
            empty.Gravity = GravityFlags.Center;
            libraryBody.AddView(empty, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Ui.Unit(12) });
            panel.AddView(libraryBody, WorkbenchUi.Grow());
            return panel;
        }
        panel.AddView(Ui.Scroll(libraryBody), WorkbenchUi.Grow());
        libraryBody.SetPadding(Ui.Unit(10), Ui.Unit(6), Ui.Unit(10), Ui.Unit(6));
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
        var sample = screen.SelectedCue is { } id ? subtitleDrafts.GetValueOrDefault(id) ?? screen.Cue.Text("text") : "";
        var label = Ui.Label(string.IsNullOrEmpty(sample) ? Ui.L("字幕") : sample, 19);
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
        card.SetPadding(Ui.Unit(8), Ui.Unit(8), Ui.Unit(8), Ui.Unit(8));
        var fill = selected ? WorkbenchUi.WithOpacity(Ui.Accent, .12f) : Ui.Panel;
        var background = Ui.Background(fill, 9);
        background.SetStroke(Ui.Unit(1), selected ? Ui.Accent : Ui.Line);
        card.Background = background;
        card.Selected = selected;
        var header = Ui.Label(title, 15, true);
        header.SetPadding(0, 0, 0, 0);
        header.SetSingleLine(true);
        header.Ellipsize = TextUtils.TruncateAt.End;
        if (preview != null)
        {
            card.AddView(preview, new LinearLayout.LayoutParams(-1, Ui.Unit(46)) { BottomMargin = Ui.Unit(4) });
        }
        card.AddView(header);
        if (detail.Length > 0)
        {
            var subtitle = Ui.Label(detail, 12);
            subtitle.SetTextColor(Ui.Secondary);
            subtitle.SetSingleLine(true);
            subtitle.Ellipsize = TextUtils.TruncateAt.End;
            subtitle.SetPadding(0, 0, 0, 0);
            card.AddView(subtitle, -1, -2);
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
        body.SetPadding(Ui.Unit(12), Ui.Unit(10), Ui.Unit(12), Ui.Unit(12));
        panel.AddView(Ui.Scroll(body), WorkbenchUi.Grow());
        if (EffectSection == "蒙版与图形")
        {
            body.AddView(new SceneGraphicsPanel(screen).Build(), -1, -2);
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
            heading.SetGravity(GravityFlags.CenterVertical);
            heading.AddView(Ui.Icon(clip["subtitleId"] == null ? "layers" : "subtitles", Ui.Foreground, 18), Ui.Unit(21), Ui.Unit(24));
            var title = Ui.Label(string.IsNullOrWhiteSpace(cueText) ? clip.Text("name") : cueText, 17, true);
            title.SetSingleLine(true);
            title.Ellipsize = TextUtils.TruncateAt.End;
            heading.AddView(title, WorkbenchUi.Grow(true));
            var openLibrary = Ui.IconButton("打开特效库", "plus", () =>
            {
                EffectSection = "特效库";
                screen.RequestRender();
            }, Ui.Accent);
            openLibrary.Background = Ui.Background(WorkbenchUi.WithOpacity(Ui.Accent, .12f), 7);
            heading.AddView(openLibrary, Ui.Unit(34), Ui.Unit(32));
            body.AddView(heading, new LinearLayout.LayoutParams(-1, Ui.Unit(41)) { BottomMargin = Ui.Unit(8) });
            var effects = ClipEffects(clip).ToArray();
            var selected = effects.FirstOrDefault(effect => effect.Text("id") == selectedEffectInstance);
            if (effects.Length > 0)
            {
                var target = Ui.Stack(true);
                target.AddView(Ui.Label(Ui.L("编辑对象")), WorkbenchUi.Grow(true));
                var selectedTitle = selected.Text("name", "片段属性");
                var picker = Ui.Stack(true);
                picker.SetGravity(GravityFlags.CenterVertical);
                picker.Focusable = true;
                picker.ContentDescription = $"{Ui.L("编辑对象")}, {Ui.L(selectedTitle)}";
                picker.Click += (_, _) =>
                {
                    var items = effects.Select(effect => (effect.Text("name"), (Action)(() => SelectInstance(effect.Text("id")))))
                        .Prepend(("片段属性", () => SelectInstance(null)));
                    Ui.Menu(picker, items);
                };
                var caption = Ui.Label(Ui.L(selectedTitle));
                caption.SetTextColor(Ui.Secondary);
                caption.ImportantForAccessibility = ImportantForAccessibility.No;
                picker.AddView(caption);
                picker.AddView(Ui.Icon("picker", Ui.Secondary, 12), Ui.Unit(16), Ui.Unit(18));
                picker.Id = Resource.Id.effects_target;
                target.AddView(picker);
                body.AddView(target, -1, Ui.Unit(42));
            }
            body.AddView(Ui.Separator(WorkbenchDesign.Color("formSeparator", Ui.Dark)), -1, Ui.Unit(1));
            if (selected != null)
            {
                var id = selected.Text("id");
                if (!effectDrafts.TryGetValue(id, out var draft))
                {
                    draft = new();
                    effectDrafts[id] = draft;
                }
                body.AddView(new EffectInstancePanel(screen, clip, selected, draft, () => EffectScript(selected), () =>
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
            var grid = new AdaptiveCards(Ui, 132, 86);
            foreach (var preset in group)
            {
                var id = preset.Text("id");
                var preview = new FrameLayout(Ui.Activity) { Background = Ui.Background(Ui.Inset, 6) };
                preview.AddView(Ui.Icon("effects", Ui.Accent, 23), new FrameLayout.LayoutParams(Ui.Unit(27), Ui.Unit(27), GravityFlags.Center));
                var card = Card(preset.Text("name"), "", selectedEffect == id, () =>
                {
                    selectedEffect = id;
                    screen.RequestRender();
                }, preview);
                card.LongClick += (_, _) => Ui.Choose(preset.Text("name"), id.Contains(':') ?
                    [("查看脚本", () => EffectScript(preset))] :
                    [("查看脚本", () => EffectScript(preset)), ("编辑个人特效", () => EffectScript(preset, canUpdate: true)),
                     ("移除个人特效", () => Ui.Confirm("移除个人特效？",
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

    private void EffectScript(JsonObject? preset, bool canUpdate = false)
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
        var save = Ui.Button(preset == null ? "存入特效库" : "另存副本", () => Save(update: false));
        form.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        TextView? update = null;
        if (canUpdate)
        {
            update = Ui.Button("更新当前特效", () => Save(update: true));
            form.Rows.AddView(update, -1, Ui.Unit(42));
        }
        void Save(bool update)
        {
            var title = name.Text?.Trim() ?? "";
            var value = source.Text ?? "";
            if (title.Length == 0 || value.Length == 0)
            {
                return;
            }
            var personalNames = Host.State.Rows("effectPresets").Where(item => !item.Text("id").StartsWith("builtin:", StringComparison.Ordinal))
                .Select(item => item.Text("name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!update && preset != null && personalNames.Contains(title))
            {
                var copy = $"{title} {Ui.L("副本")}";
                var suggestion = copy;
                for (var index = 2; personalNames.Contains(suggestion); index++)
                {
                    suggestion = $"{copy} {index}";
                }
                Ui.Prompt("副本名称", suggestion, name => Store(name.Trim(), value, update: false));
                return;
            }
            Store(title, value, update);
        }
        void Store(string title, string value, bool update)
        {
            if (title.Length == 0)
            {
                throw new FormatException("请输入特效名称。");
            }
            var args = new JsonObject { ["name"] = title, ["source"] = value, ["copy"] = preset != null && !update };
            if (update && preset?["id"] is { } id)
            {
                args["presetId"] = id.DeepClone();
            }
            Ui.Command("saveEffect", args);
            form.Dismiss();
        }
        void Validate()
        {
            save.Enabled = !string.IsNullOrWhiteSpace(name.Text) && source.Length() > 0;
            save.Alpha = save.Enabled ? 1 : .45f;
            if (update != null)
            {
                update.Enabled = save.Enabled;
                update.Alpha = save.Alpha;
            }
        }
        name.TextChanged += (_, _) => Validate();
        source.TextChanged += (_, _) => Validate();
        Validate();
        form.Show();
    }

    internal View Assets() => new ProjectAssetsPanel(Ui, () => screen.SelectedTrack, assetBrowser, clip => screen.Select(clip, move: false));
}
