using System.Globalization;
using System.Text.Json.Nodes;
using Android.App;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class KaraokeTimingEditor(WorkbenchUi ui, Func<JsonObject> cue, Func<string> draft,
    Func<(int Start, int Length)> selection, Action<int, int> selectText, Action commitText,
    Action<string, JsonObject?> apply)
{
    private LinearLayout? inline;
    private LinearLayout? expanded;
    private KaraokeTimingAxis? axis;
    private TextView? play;
    private TextView? precision;
    private TextView? add;
    private TextView? split;
    private TextView? merge;
    private bool changingSelection;
    private bool loop;
    internal JsonObject CurrentCue => cue();
    internal string Draft => draft();
    internal HashSet<string> Selection { get; } = [];
    internal string? Primary { get; private set; }
    internal bool MultiSelect { get; private set; }
    internal bool Snap { get; private set; } = true;
    internal bool Linked { get; private set; }
    internal bool ShowDurations { get; private set; }
    internal double Zoom { get; set; } = 1;
    internal double Scroll { get; set; }
    private KaraokeTimingWord[] Words => CurrentCue.Rows("karaoke").Select(KaraokeTimingWord.Read).ToArray();
    private bool Auditioning => ui.Host.Query(new() { ["kind"] = "karaokePlayback" }).Flag("active");

    internal View Inline()
    {
        inline = ui.Stack();
        inline.Id = Resource.Id.subtitles_karaoke_editor;
        Refresh();
        return inline;
    }

    private void Expand()
    {
        var dialog = new Dialog(ui.Activity);
        var page = ui.Stack();
        page.SetBackgroundColor(ui.Panel);
        var header = ui.Stack(true);
        header.AddView(ui.Label(ui.L("卡拉 OK"), 17, true), WorkbenchUi.Grow(true));
        header.AddView(ui.Button("收起", dialog.Dismiss));
        page.AddView(header, -1, ui.Unit(52));
        expanded = ui.Stack();
        expanded.SetPadding(ui.Unit(10), ui.Unit(6), ui.Unit(10), ui.Unit(8));
        expanded.Id = Resource.Id.subtitles_karaoke_editor;
        page.AddView(ui.Scroll(expanded), WorkbenchUi.Grow());
        dialog.SetContentView(page);
        dialog.DismissEvent += (_, _) =>
        {
            expanded = null;
            Refresh();
        };
        dialog.Show();
        dialog.Window?.SetLayout(-1, -1);
        Refresh();
    }

    internal void Refresh()
    {
        var container = expanded ?? inline;
        if (container == null)
        {
            return;
        }
        container.RemoveAllViews();
        var words = Words;
        Selection.IntersectWith(words.Select(word => word.Id));
        if (Primary == null || !Selection.Contains(Primary))
        {
            Primary = words.FirstOrDefault(word => Selection.Contains(word.Id))?.Id;
        }
        axis = null;
        play = precision = add = split = merge = null;
        var header = ui.Stack(true);
        header.AddView(ui.Label(ui.L("卡拉 OK"), 14, true), WorkbenchUi.Grow(true));
        var enable = ui.Button(words.Length == 0 ? "启用" : "停用",
            () => Apply("toggleKaraoke", new() { ["isEnabled"] = words.Length == 0 }));
        enable.Id = Resource.Id.subtitles_karaoke_toggle;
        enable.Enabled = Draft.Length > 0;
        header.AddView(enable);
        if (expanded == null)
        {
            var expand = ui.Button("展开卡拉 OK 编辑", Expand, symbol: "⤢");
            expand.Id = Resource.Id.subtitles_karaoke_expand;
            header.AddView(expand);
        }
        container.AddView(header, -1, ui.Unit(44));
        if (words.Length == 0)
        {
            add = ui.Button("选区计时", Create);
            container.AddView(add);
            if (CurrentCue.Rows("inactiveKaraoke").Any())
            {
                container.AddView(ui.Button("恢复已停用计时", () => Apply("toggleKaraoke", new() { ["isEnabled"] = true })));
            }
            UpdateActions();
            return;
        }

        var toolbar = new AdaptiveCards(ui, 40, 44);
        TextView Tool(string title, string icon, Action invoke, bool selected = false, int id = View.NoId)
        {
            var button = ui.Button(title, invoke, selected, icon);
            button.Id = id;
            if (selected)
            {
                button.Background = ui.Background(ui.Inset, false);
                button.Selected = true;
            }
            toolbar.AddView(button);
            return button;
        }
        play = Tool("试听", "▶", Audition);
        Tool("循环试听", "↻", () =>
        {
            loop = !loop;
            ui.Host.Perform("setAuditionLoop", new() { ["enabled"] = loop });
            Refresh();
        }, loop);
        Tool("计时吸附", "⇥", () =>
        {
            Snap = !Snap;
            Refresh();
        }, Snap, Resource.Id.subtitles_karaoke_snap);
        Tool("显示时长", "◷", () =>
        {
            ShowDurations = !ShowDurations;
            Refresh();
        }, ShowDurations);
        Tool("联动", "⇄", () =>
        {
            Linked = !Linked;
            Refresh();
        }, Linked, Resource.Id.subtitles_karaoke_linked);
        add = Tool("选区计时", "⊕", Create);
        if (CurrentCue.Rows("inactiveKaraoke").Any())
        {
            Tool("恢复已停用计时", "↶", () => Apply("toggleKaraoke", new() { ["isEnabled"] = true }));
        }
        precision = Tool("精确编辑计时", "≡", () => Inspect(precision!), id: Resource.Id.subtitles_karaoke_precision);
        Tool("多选计时组", "☑", () =>
        {
            MultiSelect = !MultiSelect;
            if (!MultiSelect)
            {
                Selection.Clear();
                if (Primary != null)
                {
                    Selection.Add(Primary);
                }
            }
            Refresh();
        }, MultiSelect, Resource.Id.subtitles_karaoke_multi_select);
        split = Tool("按字符拆分", "⋔", () =>
        {
            if (Primary != null)
            {
                Apply("splitKaraokeClip", new() { ["karaokeClipId"] = Primary });
            }
        });
        merge = Tool("合并选中计时组", "⋎", Merge);
        Tool("适配整句", "↔", () =>
        {
            Zoom = 1;
            Scroll = 0;
            axis?.RequestLayout();
            axis?.Invalidate();
        });
        Tool("重新生成逐字计时", "⟳", () => Apply("generateKaraokeTiming"), id: Resource.Id.subtitles_karaoke_generate);
        container.AddView(toolbar, -1, -2);
        axis = new(ui, this, CurrentCue, expanded != null);
        container.AddView(axis, -1, -2);
        if (expanded != null)
        {
            container.AddView(ui.Label(ui.L("长按词块左半边调整起点，右半边调整终点。"), 11));
        }
        UpdateActions();
        if (Auditioning)
        {
            PollPlayback(play);
        }
    }

    private void UpdateActions()
    {
        var words = Words;
        var word = words.FirstOrDefault(item => item.Id == Primary);
        if (play != null)
        {
            var auditioning = Auditioning;
            play.Text = auditioning ? "■" : "▶";
            play.ContentDescription = ui.L(auditioning ? "停止试听" : "试听");
        }
        SetEnabled(play, ui.Host.State.Flag("canAuditionSubtitle"));
        SetEnabled(add, CanCreate(selection()));
        SetEnabled(precision, word != null);
        SetEnabled(split, word != null && StringInfo.ParseCombiningCharacters(word.Text(Draft)).Length >= 2);
        SetEnabled(merge, CanMerge(words.Where(item => Selection.Contains(item.Id)).OrderBy(item => item.StartIndex).ToArray()));
    }

    private static void SetEnabled(View? button, bool enabled)
    {
        if (button != null)
        {
            button.Enabled = enabled;
            button.Alpha = enabled ? 1 : .45f;
        }
    }

    internal void FollowText()
    {
        if (changingSelection)
        {
            return;
        }
        var (start, length) = selection();
        var end = start + length;
        var word = Words.FirstOrDefault(word => word.StartIndex <= start && word.EndIndex >= end
            && (length > 0 || start < word.EndIndex || start == Draft.Length));
        if (word != null && Primary == word.Id && start == word.StartIndex && length == word.Length)
        {
            UpdateActions();
            return;
        }
        if (Primary != word?.Id)
        {
            Stop();
        }
        Selection.Clear();
        Primary = word?.Id;
        if (word != null)
        {
            Selection.Add(word.Id);
        }
        axis?.UpdateSelection();
        axis?.RevealPrimary();
        UpdateActions();
    }

    internal void Select(KaraokeTimingWord? requested, bool tap)
    {
        changingSelection = true;
        try
        {
            var before = Primary;
            var (start, _) = selection();
            commitText();
            var words = Words;
            var word = words.FirstOrDefault(word => word.Id == requested?.Id);
            if (word == null)
            {
                Selection.Clear();
                Primary = null;
            }
            else if (tap && MultiSelect && Selection.Remove(word.Id))
            {
                if (Primary == word.Id)
                {
                    Primary = words.FirstOrDefault(item => Selection.Contains(item.Id))?.Id;
                }
            }
            else
            {
                if (!MultiSelect && !Selection.Contains(word.Id))
                {
                    Selection.Clear();
                }
                Selection.Add(word.Id);
                Primary = word.Id;
            }
            if (before != Primary)
            {
                Stop();
            }
            var selected = words.FirstOrDefault(item => item.Id == Primary);
            selectText(selected?.StartIndex ?? start, selected?.Length ?? 0);
            UpdateActions();
            if (tap && !MultiSelect && word != null && before == word.Id)
            {
                Inspect(axis?.SelectedTile(word.Id) ?? precision!);
            }
        }
        finally
        {
            changingSelection = false;
        }
    }

    internal void CommitDrag(JsonObject change) => Apply("updateKaraokeClip", change);

    private void Apply(string kind, JsonObject? arguments = null)
    {
        changingSelection = true;
        try
        {
            apply(kind, arguments);
            Stop();
            Refresh();
        }
        finally
        {
            changingSelection = false;
        }
    }

    private void Audition()
    {
        if (Auditioning)
        {
            Stop();
            UpdateActions();
            return;
        }
        commitText();
        var current = CurrentCue;
        var word = Words.FirstOrDefault(item => item.Id == Primary);
        var start = current["start"].Seconds();
        var end = current["end"].Seconds();
        var origin = start - current["animationOffset"].Seconds();
        var lower = Math.Max(start, word == null ? start : origin + word.Start.Seconds);
        var upper = Math.Min(end, word == null ? end : origin + word.End.Seconds);
        if (upper > lower)
        {
            ui.Host.Perform("audition", new() { ["start"] = lower, ["end"] = upper, ["loop"] = loop, ["karaoke"] = true });
            UpdateActions();
            PollPlayback(play);
        }
    }

    private void PollPlayback(TextView? button)
    {
        button?.PostDelayed(() =>
        {
            if (button.IsAttachedToWindow && button == play)
            {
                UpdateActions();
                if (Auditioning)
                {
                    PollPlayback(button);
                }
            }
        }, 150);
    }

    internal void Stop() => ui.Host.Perform("stopAudition");

    private bool CanCreate((int Start, int Length) range)
    {
        var text = Draft;
        if (range.Start < 0 || range.Length <= 0 || range.Start > text.Length - range.Length)
        {
            return false;
        }
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var end = range.Start + range.Length;
        if (Array.BinarySearch(boundaries, range.Start) < 0 || end < text.Length && Array.BinarySearch(boundaries, end) < 0)
        {
            return false;
        }
        return text != CurrentCue.Text("text") || !CurrentCue.Rows("karaoke").Concat(CurrentCue.Rows("inactiveKaraoke"))
            .Select(KaraokeTimingWord.Read).Any(word => word.StartIndex < end && range.Start < word.EndIndex);
    }

    private void Create()
    {
        var range = selection();
        if (!CanCreate(range))
        {
            return;
        }
        commitText();
        if (!CanCreate(range))
        {
            return;
        }
        var text = Draft.Substring(range.Start, range.Length);
        var current = CurrentCue;
        var cueDuration = current["end"].Seconds() - current["start"].Seconds();
        var cursor = Math.Clamp(ui.Host.PositionSeconds - current["start"].Seconds(), 0, cueDuration);
        var initialStart = EditingTimestamp.FromSeconds(cursor);
        var initialEnd = EditingTimestamp.FromSeconds(Math.Max(cursor + .08, cueDuration));
        ui.Fields("添加选区计时", [("相对起点", initialStart.Display()), ("相对终点", initialEnd.Display())], result =>
        {
            var start = initialStart.ParseEdit(result[0]);
            var end = initialEnd.ParseEdit(result[1]);
            if (!CanCreate(range) || selection() != range || Draft.Substring(range.Start, range.Length) != text || start.CompareTo(end) >= 0)
            {
                throw new InvalidOperationException("请输入有效且递增的计时范围，并选择完整字符。");
            }
            Apply("createKaraokeClip", new()
            {
                ["startIndex"] = range.Start,
                ["length"] = range.Length,
                ["start"] = start.Write(),
                ["end"] = end.Write()
            });
            Select(Words.FirstOrDefault(word => word.StartIndex == range.Start && word.Length == range.Length), false);
        });
    }

    private static bool CanMerge(KaraokeTimingWord[] chosen)
    {
        return chosen.Length > 1 && chosen.Zip(chosen.Skip(1)).All(pair => pair.First.EndIndex == pair.Second.StartIndex
            && pair.First.End.CompareTo(pair.Second.Start) == 0 && pair.First.HighlightKind == pair.Second.HighlightKind);
    }

    private void Merge()
    {
        var chosen = Words.Where(item => Selection.Contains(item.Id)).OrderBy(item => item.StartIndex).ToArray();
        if (CanMerge(chosen))
        {
            Apply("mergeKaraokeClips", new() { ["ids"] = WorkbenchData.List(chosen.Select(word => word.Id)) });
            Selection.Clear();
            Select(Words.FirstOrDefault(word => word.Id == chosen[0].Id), false);
        }
    }

    private void Inspect(View anchor)
    {
        if (Words.FirstOrDefault(word => word.Id == Primary) is not { } word)
        {
            return;
        }
        new KaraokeTimingInspector(ui, CurrentCue, Words, word, Linked, Apply).Show(expanded ?? inline!, anchor);
    }
}
