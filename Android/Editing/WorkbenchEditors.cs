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
    private readonly Dictionary<string, RichSubtitleDraft> subtitleDrafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonObject> styleDrafts = new(StringComparer.Ordinal);

    internal View Subtitles()
    {
        var column = Ui.Stack();
        var tools = Ui.Stack(true);
        tools.Id = Resource.Id.subtitles_toolbar;
        var track = screen.Track;
        SynchronizeEditingProject();
        tools.SetGravity(GravityFlags.CenterVertical);
        var buttonSize = WorkbenchToolbarButton.Size(Ui);
        var spacing = WorkbenchToolbarButton.Spacing(Ui);
        tools.SetPadding(Ui.Unit(3), 0, Ui.Unit(3), 0);
        WorkbenchToolbarButton AddTool(string name, string icon, Action action, bool selected = false,
            bool enabled = true, bool checkable = false, Android.Graphics.Color? foreground = null, string? caption = null)
        {
            var button = Ui.ToolbarButton(name, icon, action, selected, enabled, checkable, foreground, caption);
            tools.AddView(button, new LinearLayout.LayoutParams(caption == null ? buttonSize : -2, buttonSize)
            {
                MarginStart = tools.ChildCount == 0 ? 0 : spacing
            });
            return button;
        }
        WorkbenchToolbarButton AddMenu(string name, string icon, Func<IEnumerable<WorkbenchMenuItem>> entries,
            bool selected = false, string? caption = null)
        {
            var menu = Ui.ToolbarButton(name, icon, anchor => Ui.Menu(anchor, entries()), selected, caption: caption);
            tools.AddView(menu, new LinearLayout.LayoutParams(caption == null ? buttonSize : -2, buttonSize)
            {
                MarginStart = tools.ChildCount == 0 ? 0 : spacing
            });
            return menu;
        }

        IEnumerable<WorkbenchMenuItem> TrackOptions()
        {
            foreach (var item in Host.State.Rows("tracks"))
            {
                yield return new(item.Text("name"), () =>
                {
                    CommitSubtitleDrafts();
                    screen.SelectedTrack = item.Text("id");
                    screen.SelectedLayer = screen.SelectedCue = null;
                    screen.Selection.Clear();
                    subtitleFocus = null;
                    screen.RequestRender();
                }, item.Text("id") == track.Text("id"), "subtitles");
            }
            if (Host.State.Rows("sceneTracks").FirstOrDefault(item => item.Text("id") == track.Text("id")) is { } target)
            {
                yield return new("管理当前轨道", Icon: "settings", StartsSection: true,
                    Children: () => TrackMenu(target, managementOnly: true), ResourceName: "subtitles_track_manage");
            }
            yield return new("新建轨道", () => Ui.Prompt("轨道名称", "", name => Ui.Command("appendTrack", new() { ["name"] = name })), Icon: "plus");
        }

        IEnumerable<WorkbenchMenuItem> FilterOptions()
        {
            yield return new("所有字幕", () => Filter(null), tagFilter == null, "filter");
            yield return new("未标记", () => Filter(""), tagFilter == "");
            foreach (var tag in Host.State.Rows("colorTags"))
            {
                yield return new(tag.Text("name"), () => Filter(tag.Text("id")), tagFilter == tag.Text("id"));
            }
        }
        Ui.Identify(AddMenu("字幕轨道", "subtitles", TrackOptions, caption: track?.Text("name") ?? Ui.L("字幕轨道")), "subtitles_track");
        Ui.Identify(AddMenu("颜色标签筛选", "filter", FilterOptions, tagFilter != null), "subtitles_filter");
        AddTool("添加字幕", "plus", AddCue).Id = Resource.Id.subtitles_add;
        var selectedIds = SelectedIds();
        var delete = AddTool("删除字幕", "trash", () => DeleteSubtitles(SelectedIds()), enabled: selectedIds.Length > 0,
            foreground: WorkbenchDesign.Color("destructive", Ui.Dark));
        var split = AddTool("在播放头拆分字幕", "scissors", () =>
        {
            if (SelectedIds() is [var id])
            {
                CommitSubtitleDrafts();
                SplitSubtitle(id);
            }
        }, enabled: selectedIds.Length == 1);
        split.Id = Resource.Id.subtitles_split;
        var merge = AddTool("合并字幕", "merge", () => Shortcut(18), enabled: selectedIds.Length > 1);
        merge.Id = Resource.Id.subtitles_merge;
        var details = AddTool("字幕详情", "textSelection", () =>
        {
            if (PrimarySubtitle(SelectedSubtitles()) is { } selected)
            {
                EditCue(selected);
            }
        }, enabled: selectedIds.Length > 0);
        Ui.Identify(details, "subtitles_details");
        Ui.Identify(AddTool("语音分析", "speechAnalysis", screen.ShowSpeech), "subtitles_speechAnalysis");
        AddTool("显示时间", "clock", () => ToggleSubtitleDisplay("SubtitleListHideTimes"), !Host.Settings.Flag("SubtitleListHideTimes"),
            checkable: true).Id = Resource.Id.subtitles_show_time;
        AddTool("显示时长", "timer", () => ToggleSubtitleDisplay("SubtitleListHideDuration"), !Host.Settings.Flag("SubtitleListHideDuration"),
            checkable: true).Id = Resource.Id.subtitles_show_duration;
        AddMenu("字幕工具", "more", SubtitleTools, multi).Id = Resource.Id.subtitles_tools;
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
            id => subtitleDrafts.GetValueOrDefault(id)?.Text, cue =>
            {
                PickSubtitle(cue);
                var count = SelectedIds().Length;
                delete.SetState(false, count > 0);
                split.SetState(false, count == 1);
                merge.SetState(false, count > 1);
                details.SetState(false, count > 0);
            }, SubtitleRowMenu,
            (cue, value, start, length) => DraftFor(cue.Text("id")).Change(Host, cue, value, start, length, inline: true),
            CommitSubtitleDraft, cue =>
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

    private RichSubtitleDraft DraftFor(string id)
    {
        if (!subtitleDrafts.TryGetValue(id, out var draft))
        {
            draft = new();
            subtitleDrafts.Add(id, draft);
        }
        return draft;
    }

    private void CommitSubtitleDraft(JsonObject cue)
    {
        var id = cue.Text("id");
        if (subtitleProject != Host.State.Text("id") || !subtitleDrafts.TryGetValue(id, out var draft))
        {
            return;
        }
        var current = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues")).FirstOrDefault(item => item.Text("id") == id);
        if (current != null && draft.Text is { } value)
        {
            var command = new JsonObject { ["id"] = id, ["text"] = value };
            draft.Attach(command);
            Ui.Command("replaceText", command);
            draft.Clear();
        }
    }

    private void CommitSubtitleDrafts()
    {
        var pending = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues"))
            .Where(cue => subtitleDrafts.GetValueOrDefault(cue.Text("id"))?.Text != null).ToArray();
        foreach (var cue in pending)
        {
            CommitSubtitleDraft(cue);
        }
    }

    internal void FlushSubtitleDrafts()
    {
        if (screen.Root.FindFocus() is SubtitleSelectionEditText editor)
        {
            editor.FinishComposition();
        }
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

    private IEnumerable<WorkbenchMenuItem> SubtitleRowMenu(JsonObject cue)
    {
        var selected = SelectedSubtitles().ToArray();
        var included = selected.Any(row => row.Text("id") == cue.Text("id"));
        var rows = included ? selected : [cue];
        var ids = rows.Select(row => row.Text("id")).ToArray();
        return [
            new("复制片段", () => CopySubtitleRows(rows), Icon: "document"),
            new("在播放头粘贴片段", CanPaste(screen.Track?.Text("id")) ? () => PasteClips(screen.Track?.Text("id")) : null),
            new("字幕详情", () => EditCue(cue), Icon: "textSelection"),
            new("平移字幕", () => ShiftSubtitles(ids)),
            new("颜色标签", Children: () => TagSubtitles(ids)),
            new("删除字幕", () => DeleteSubtitles(ids), Icon: "trash", Destructive: true)
        ];
    }

    private IEnumerable<JsonObject> VisibleSubtitles() =>
        screen.Track.Rows("cues").Where(cue => tagFilter == null || cue.Text("colorTagId") == tagFilter);

    private IEnumerable<JsonObject> SelectedSubtitles() => VisibleSubtitles()
        .Where(cue => multi ? screen.Selection.Contains(cue.Text("layerId")) : cue.Text("id") == screen.SelectedCue);

    private string[] SelectedIds() => SelectedSubtitles().Select(cue => cue.Text("id")).ToArray();

    private JsonObject? PrimarySubtitle(IEnumerable<JsonObject> cues) =>
        cues.FirstOrDefault(cue => cue.Text("id") == screen.SelectedCue) ?? cues.FirstOrDefault();

    private IEnumerable<WorkbenchMenuItem> SubtitleTools()
    {
        var rows = SelectedSubtitles().ToArray();
        var ids = rows.Select(row => row.Text("id")).ToArray();
        var track = screen.Track?.Text("id");
        return [
            new(multi ? "结束多选" : "多选字幕", ToggleSubtitleSelection, multi),
            new("全选可见字幕", VisibleSubtitles().Any() ? SelectVisibleSubtitles : null, Icon: "check"),
            new("复制片段", ids.Length > 0 ? () => CopySubtitleRows(rows) : null, Icon: "document"),
            new("在播放头粘贴片段", CanPaste(track) ? () => PasteClips(track) : null),
            new("平移字幕", ids.Length > 0 ? () => ShiftSubtitles(ids) : null),
            new("颜色标签", Children: ids.Length > 0 ? () => TagSubtitles(ids) : null)
        ];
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
            CommitSubtitleDrafts();
            Ui.Command("shiftSubtitles", new()
            {
                ["ids"] = WorkbenchData.List(ids),
                ["time"] = new EditingTimestamp(milliseconds, 1_000).Write()
            });
        });
    }

    private IEnumerable<WorkbenchMenuItem> TagSubtitles(string[] ids)
    {
        var tags = Host.State.Rows("tracks").SelectMany(track => track.Rows("cues"))
            .Where(cue => ids.Contains(cue.Text("id"))).Select(cue => cue.Text("colorTagId")).Distinct().ToArray();
        yield return new("清除标签", () => Apply(null), tags is [""]);
        foreach (var tag in Host.State.Rows("colorTags"))
        {
            var id = tag.Text("id");
            yield return new(tag.Text("name"), () => Apply(id), tags is [var current] && current == id);
        }

        void Apply(string? tag)
        {
            CommitSubtitleDrafts();
            Ui.Command("tagSubtitles", new() { ["ids"] = WorkbenchData.List(ids), ["colorTagId"] = tag });
        }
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
        new RichCueDialog(screen, cue, DraftFor(id)).Show();
    }

    internal bool HasSubtitleDrafts => subtitleProject == Host.State.Text("id") &&
        subtitleDrafts.Values.Any(draft => draft.Text != null);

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
        CommitSubtitleDrafts();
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

    internal IEnumerable<WorkbenchMenuItem> ClipMenu(JsonObject clip)
    {
        var id = clip.Text("id");
        var track = clip.Text("trackId");
        var included = screen.Selection.Contains(id);
        var group = included ? screen.Selection.ToArray() : [id];
        var primary = screen.SelectedLayer is { } current && group.Contains(current) ? current : id;
        var reference = included ? screen.SelectedTrack : track;
        var choices = new List<WorkbenchMenuItem>
        {
            new("复制片段", () => CopyClips(group, primary, reference)),
            new("在播放头粘贴片段", CanPaste(track) ? () => PasteClips(track) : null),
            new(included ? "从片段选择中移除" : "加入片段选择",
                !included || group.Length > 1 ? () => ToggleClipSelection(clip) : null),
            new("删除片段", () => DeleteClips(group), Icon: "trash", Destructive: true),
            new("动画", Icon: "diamond", StartsSection: true, Children: new SceneEditor(screen, clip).Actions)
        };
        if (clip["subtitleId"] is { } subtitle)
        {
            var cue = Host.State.Rows("tracks").SelectMany(row => row.Rows("cues"))
                .FirstOrDefault(row => row.Text("id") == subtitle.ToString());
            if (cue != null)
            {
                choices.Add(new("字幕详情", () =>
                {
                    screen.Select(clip);
                    EditCue(cue);
                }));
                choices.Add(new("在播放头拆分字幕", group.Length == 1 ? () => SplitSubtitle(cue.Text("id")) : null));
            }
        }
        return choices;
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

    internal IEnumerable<WorkbenchMenuItem> TrackMenu(JsonObject track, EditingTimestamp? creationTime = null, bool managementOnly = false)
    {
        var id = track.Text("id");
        var trackIds = Host.State.Rows("sceneTracks").Select(t => t.Text("id")).ToArray();
        var position = Array.IndexOf(trackIds, id);
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(i => i!.ToString()).ToHashSet() ?? trackIds.ToHashSet();
        List<WorkbenchMenuItem> choices = [
            new("轨道改名", () => Ui.Prompt("轨道名称", track.Text("name"), name => Ui.Command("renameTrack", new() { ["trackId"] = id, ["name"] = name }))),
            new("轨道上移", position > 0 ? () => Ui.Command("moveTrack", new() { ["trackId"] = id, ["index"] = position - 1 }) : null),
            new("轨道下移", position >= 0 && position + 1 < trackIds.Length ? () => Ui.Command("moveTrack", new() { ["trackId"] = id, ["index"] = position + 1 }) : null),
            new(visible.Contains(id) ? "禁用轨道" : "启用轨道", () =>
            {
                if (!visible.Remove(id))
                {
                    visible.Add(id);
                }

                Host.Perform("setVisibleTracks", new() { ["ids"] = WorkbenchData.List(visible) });
            }),
            new("删除轨道", Delete, Icon: "trash", Destructive: true)
        ];
        if (managementOnly)
        {
            return choices;
        }
        choices.Add(new("在播放头粘贴片段", CanPaste(id) ? () => PasteClips(id) : null));
        choices.Add(new("添加轨道", () => Ui.Prompt("轨道名称", "", name => Ui.Command("appendTrack", new() { ["name"] = name })),
            Icon: "plus", StartsSection: true));
        choices.Add(new("添加图形", Children: () => SceneEditor.Shapes(screen, id)));
        if (creationTime is { } start)
        {
            var projectId = Host.State.Text("id");
            choices.Insert(0, new("创建字幕片段", () =>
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
        return choices;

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

    private string StyleSection
    {
        get => Host.WorkspaceSection(styles: true) ?? "当前样式";
        set => Host.SetWorkspaceSection(styles: true, value);
    }

    private string EffectSection
    {
        get => Host.WorkspaceSection(styles: false) ?? "特效编辑";
        set => Host.SetWorkspaceSection(styles: false, value);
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
            if (title == "样式库")
            {
                button.Id = Resource.Id.styles_library;
            }
            else if (title == "特效库")
            {
                button.Id = Resource.Id.effects_library;
            }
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
                var rich = new RichCueDialog(screen, cue, DraftFor(cueId));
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
        var import = Ui.Button("导入样式", () => Host.Perform("effectLibrary", new() { ["page"] = "transfer" }));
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
                Ui.ContextMenu(card, () => id.StartsWith("project:") ?
                    [new("保存样式", () => Ui.Prompt("样式名称", preset.Text("name"), name => Ui.Command("saveStyle", new() { ["name"] = name, ["style"] = preset["style"]!.DeepClone() })))] :
                    [new("编辑样式", () => Host.Perform("effectLibrary", new()
                    {
                        ["page"] = "styles", ["editor"] = "style", ["preset"] = preset.DeepClone()
                    }))]);
                cards.AddView(card);
            }
            libraryBody.AddView(cards);
        }
        return panel;
    }

    private View StyleSample(JsonNode? style)
    {
        var sample = screen.SelectedCue is { } id ? subtitleDrafts.GetValueOrDefault(id)?.Text ?? screen.Cue.Text("text") : "";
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
                    var items = effects.Select(effect => new WorkbenchMenuItem(effect.Text("name"),
                        () => SelectInstance(effect.Text("id")), effect.Text("id") == selectedEffectInstance))
                        .Prepend(new WorkbenchMenuItem("片段属性", () => SelectInstance(null), selected == null));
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
        var import = Ui.Button("导入特效", () => Host.Perform("effectLibrary", new() { ["page"] = "transfer" }));
        import.Id = Resource.Id.effects_import;
        tools.AddView(import);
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
                Ui.ContextMenu(card, () => id.Contains(':') ?
                    [new("查看脚本", () => EffectScript(preset))] :
                    [new("查看脚本", () => EffectScript(preset)), new("编辑个人特效", () => EffectScript(preset, canUpdate: true))]);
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
        Host.Perform("effectLibrary", new()
        {
            ["page"] = "effects",
            ["editor"] = "script",
            ["preset"] = preset?.DeepClone(),
            ["edit"] = preset is null || canUpdate
        });
    }

    internal View Assets() => new ProjectAssetsPanel(Ui, () => screen.SelectedTrack, assetBrowser, clip => screen.Select(clip, move: false));
}
