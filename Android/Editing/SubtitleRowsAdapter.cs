using System.Globalization;
using System.Text.Json.Nodes;
using Android.Content;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleRowsAdapter(WorkbenchUi ui, JsonObject[] cues, Func<string, bool> selected,
    bool multi, bool showTimes, bool showDuration, Func<string, string?> draft,
    Action<JsonObject> select, Action<JsonObject> menu, Action<JsonObject, string> change,
    Action<JsonObject> commit, Action<JsonObject> advance, Func<string?> requestedFocus,
    Action<string, bool> focusChanged) : BaseAdapter<JsonObject>
{
    private readonly Dictionary<string, Action> selectionViews = [];
    private bool initialFocusEstablished;
    public override int Count => cues.Length;
    public override JsonObject this[int position] => cues[position];
    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var cue = cues[position];
        var id = cue.Text("id");
        var wide = parent?.Width >= ui.Unit(500);
        var row = ui.Stack(true);
        var indexColumn = ui.Stack();
        indexColumn.SetPadding(0, ui.Unit(3), 0, 0);
        var indexLabel = ui.Button($"第 {position + 1} 条字幕", () =>
        {
            select(cue);
            RefreshVisibleSelection();
        });
        indexLabel.Id = Resource.Id.subtitles_row_select;
        indexLabel.SetMinimumWidth(0);
        indexLabel.SetMinimumHeight(0);
        indexLabel.SetPadding(0, 0, 0, 0);
        indexLabel.TextSize = 12;
        indexLabel.Typeface = Android.Graphics.Typeface.Monospace;
        indexColumn.AddView(indexLabel, -1, ui.Unit(24));
        var tagId = cue.Text("colorTagId");
        if (ui.Host.State.Rows("colorTags").FirstOrDefault(tag => tag.Text("id") == tagId) is { } tag)
        {
            var dot = new View(ui.Activity) { ContentDescription = tag.Text("name") };
            dot.Background = ui.Background(WorkbenchUi.FromCss(tag.Text("colorHex"), "#717C89"), 4);
            indexColumn.AddView(dot, new LinearLayout.LayoutParams(ui.Unit(7), ui.Unit(7)) { Gravity = GravityFlags.CenterHorizontal });
        }
        row.AddView(indexColumn, ui.Unit(28), -2);
        row.SetMinimumHeight(ui.Unit(36));
        row.SetPadding(ui.Unit(7), ui.Unit(4), ui.Unit(9), ui.Unit(4));
        var layout = ui.Stack(wide);
        if (wide)
        {
            layout.SetGravity(GravityFlags.CenterVertical);
        }
        layout.SetPadding(ui.Unit(6), 0, 0, 0);
        var metadata = ui.Stack(true);
        metadata.SetGravity(GravityFlags.CenterVertical);
        var type = cue.Rows("karaoke").Any() ? "卡拉 OK" : cue.Rows("inlineStyles").Any() ? "富文本" : "纯文本";
        var typeLabel = ui.Label(ui.L(type), 10);
        typeLabel.SetTextColor(ui.Secondary);
        typeLabel.SetPadding(0, 0, ui.Unit(5), 0);
        metadata.AddView(typeLabel, -2, -1);
        if (showTimes)
        {
            AddTiming(metadata, cue, "start", "起点");
            AddTiming(metadata, cue, "end", "终点");
        }
        if (showDuration)
        {
            var duration = cue["end"].Seconds() - cue["start"].Seconds();
            var label = ui.Label(duration.ToString("0.000", CultureInfo.CurrentCulture) + " s", 10);
            label.SetTextColor(ui.Secondary);
            label.Typeface = Android.Graphics.Typeface.Monospace;
            metadata.AddView(label, -2, -1);
        }
        layout.AddView(metadata, -2, ui.Unit(showTimes ? 26 : 18));

        var editor = new SubtitleSelectionEditText(ui.Activity)
        {
            Id = Resource.Id.subtitles_edit_text,
            Text = draft(id) ?? cue.Text("text"),
            TextSize = 14,
            Hint = ui.L("空字幕"),
            ContentDescription = ui.L("编辑字幕正文"),
            Gravity = GravityFlags.CenterVertical,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences,
            ImeOptions = ImeAction.Next
        };
        var shouldFocus = !multi && requestedFocus() == id;
        editor.Focusable = shouldFocus;
        editor.FocusableInTouchMode = shouldFocus;
        editor.SetTextColor(ui.Foreground);
        editor.SetHintTextColor(ui.Secondary);
        editor.SetPadding(ui.Unit(7), ui.Unit(3), ui.Unit(7), ui.Unit(3));
        editor.SetBackgroundColor(Android.Graphics.Color.Transparent);
        editor.SetMinimumHeight(ui.Unit(28));
        editor.SetMaxLines(3);
        layout.AddView(editor, wide ? new LinearLayout.LayoutParams(0, -2, 1) : new LinearLayout.LayoutParams(-1, -2));
        row.AddView(layout, new LinearLayout.LayoutParams(0, -2, 1));
        row.LongClickable = true;
        row.LongClick += (_, e) =>
        {
            ui.Run(() => menu(cue));
            e.Handled = true;
        };
        editor.LongClick += (_, e) =>
        {
            if (editor.HasFocus)
            {
                return;
            }
            ui.Run(() => menu(cue));
            e.Handled = true;
        };
        editor.Click += (_, _) => ui.Run(() =>
        {
            if (multi)
            {
                select(cue);
                RefreshVisibleSelection();
            }
            else if (!editor.HasFocus)
            {
                editor.Post(() => Focus(cue, editor));
            }
        });
        editor.TextChanged += (_, _) => change(cue, editor.Text ?? "");
        editor.EditorAction += (_, e) =>
        {
            if (e.ActionId == ImeAction.Next || e.Event is { KeyCode: Keycode.Enter, Action: KeyEventActions.Down } key && !key.IsShiftPressed)
            {
                e.Handled = true;
                ui.Run(() =>
                {
                    commit(cue);
                    advance(cue);
                });
            }
        };
        editor.FocusChange += (_, e) =>
        {
            if (e.HasFocus)
            {
                editor.Id = Resource.Id.subtitles_text;
                editor.SetBackgroundColor(ui.Inset);
                initialFocusEstablished = true;
                focusChanged(id, true);
                RefreshVisibleSelection();
                ShowKeyboard(editor);
            }
            else
            {
                editor.Post(() =>
                {
                    if (editor.IsAttachedToWindow && editor.HasWindowFocus && !editor.HasFocus)
                    {
                        editor.Id = Resource.Id.subtitles_edit_text;
                        editor.SetBackgroundColor(Android.Graphics.Color.Transparent);
                        editor.FocusableInTouchMode = false;
                        editor.Focusable = false;
                        focusChanged(id, false);
                        ui.Run(() => commit(cue));
                    }
                });
            }
        };
        indexLabel.LongClick += (_, e) =>
        {
            ui.Run(() => menu(cue));
            e.Handled = true;
        };
        RefreshSelection();
        Action refresh = RefreshSelection;
        row.ViewAttachedToWindow += (_, _) =>
        {
            selectionViews[id] = refresh;
            refresh();
        };
        row.ViewDetachedFromWindow += (_, _) =>
        {
            if (selectionViews.TryGetValue(id, out var currentRefresh) && currentRefresh == refresh)
            {
                selectionViews.Remove(id);
            }
        };
        return row;

        void RefreshSelection()
        {
            var active = selected(id);
            row.Selected = active;
            row.SetBackgroundColor(active ? WorkbenchUi.WithOpacity(ui.Accent, .12f) : ui.Panel);
            indexLabel.Text = multi ? active ? "◉" : "○" : (position + 1).ToString("00", CultureInfo.InvariantCulture);
            indexLabel.SetTextColor(active ? ui.Accent : ui.Secondary);
            var canFocusTiming = !multi && (initialFocusEstablished || requestedFocus() is null);
            for (var index = 0; index < metadata.ChildCount; index++)
            {
                if (metadata.GetChildAt(index) is EditText timing)
                {
                    timing.Focusable = canFocusTiming;
                    timing.FocusableInTouchMode = canFocusTiming;
                }
            }
        }

    }

    internal void FocusAfterLayout(ListView list, int position, Func<bool> current)
    {
        EventHandler? layout = null;
        ViewTreeObserver? observer = null;
        var complete = false;
        var posted = false;
        void Stop()
        {
            complete = true;
            if (observer?.IsAlive == true)
            {
                observer.GlobalLayout -= layout;
            }
        }
        void ScheduleFocus()
        {
            if (complete || posted)
            {
                return;
            }
            posted = true;
            list.Post(() =>
            {
                posted = false;
                if (complete || !list.IsAttachedToWindow)
                {
                    return;
                }
                if (!current())
                {
                    Stop();
                    return;
                }
                var childIndex = position - list.FirstVisiblePosition;
                if (childIndex >= 0 && childIndex < list.ChildCount && list.GetChildAt(childIndex) is { } item)
                {
                    var editor = (item.FindViewById(Resource.Id.subtitles_edit_text)
                        ?? item.FindViewById(Resource.Id.subtitles_text)) as SubtitleSelectionEditText;
                    if (editor != null && editor.Height > 0 && Focus(cues[position], editor))
                    {
                        Stop();
                    }
                }
            });
        }
        layout = (_, _) => ScheduleFocus();
        list.ViewAttachedToWindow += (_, _) =>
        {
            observer = list.ViewTreeObserver;
            if (observer != null)
            {
                observer.GlobalLayout += layout;
            }
            list.SetSelectionFromTop(position, 0);
            ScheduleFocus();
        };
        list.ViewDetachedFromWindow += (_, _) => Stop();
    }

    private bool Focus(JsonObject cue, SubtitleSelectionEditText editor)
    {
        if (multi || !editor.IsAttachedToWindow)
        {
            return false;
        }
        if (editor.HasFocus)
        {
            return true;
        }
        select(cue);
        RefreshVisibleSelection();
        editor.Focusable = true;
        editor.FocusableInTouchMode = true;
        if (!editor.RequestFocus())
        {
            return false;
        }
        editor.SetSelection(editor.Length());
        return true;
    }

    private void ShowKeyboard(EditText editor)
    {
        editor.Post(() =>
        {
            if (editor.IsAttachedToWindow && editor.HasFocus
                && ui.Activity.GetSystemService(Context.InputMethodService) is InputMethodManager input)
            {
                input.ShowSoftInput(editor, ShowFlags.Implicit);
            }
        });
    }

    private void RefreshVisibleSelection()
    {
        foreach (var refresh in selectionViews.Values.ToArray())
        {
            refresh();
        }
    }

    private void AddTiming(LinearLayout metadata, JsonObject cue, string key, string title)
    {
        var time = EditingTimestamp.From(cue[key]).DisplayRounded();
        var field = new EditText(ui.Activity)
        {
            Id = key == "start" ? Resource.Id.subtitles_start : Resource.Id.subtitles_end,
            Text = time,
            ContentDescription = ui.L(title),
            TextSize = 10,
            Typeface = Android.Graphics.Typeface.Monospace,
            ImeOptions = ImeAction.Done,
            Enabled = !multi
        };
        field.SetTextColor(ui.Secondary);
        field.SetPadding(ui.Unit(3), 0, ui.Unit(3), 0);
        field.SetSingleLine(true);
        field.FocusableInTouchMode = false;
        field.Focusable = false;
        field.SetBackgroundColor(Android.Graphics.Color.Transparent);
        field.Click += (_, _) => field.Post(() =>
        {
            if (field.IsAttachedToWindow && field.Enabled && !field.HasFocus)
            {
                field.Focusable = true;
                field.FocusableInTouchMode = true;
                if (field.RequestFocus())
                {
                    ShowKeyboard(field);
                }
            }
        });
        field.FocusChange += (_, e) =>
        {
            if (e.HasFocus)
            {
                field.SetBackgroundColor(ui.Inset);
                if (!selected(cue.Text("id")))
                {
                    select(cue);
                    RefreshVisibleSelection();
                }
            }
            else
            {
                field.SetBackgroundColor(Android.Graphics.Color.Transparent);
                if (field.Text != time)
                {
                    ui.Run(() =>
                    {
                        commit(cue);
                        var next = EditingTimestamp.Parse(field.Text ?? "");
                        var other = EditingTimestamp.From(cue[key == "start" ? "end" : "start"]);
                        if (next.Numerator < 0 || (key == "start" ? next.CompareTo(other) >= 0 : next.CompareTo(other) <= 0))
                        {
                            throw new InvalidOperationException("请输入有效且递增的计时范围，并选择完整字符。");
                        }
                        ui.Command("updateTiming", new()
                        {
                            ["id"] = cue.Text("id"),
                            ["start"] = (key == "start" ? next : other).Write(),
                            ["end"] = (key == "end" ? next : other).Write()
                        });
                    });
                }
            }
        };
        field.EditorAction += (_, e) =>
        {
            if (e.ActionId == ImeAction.Done)
            {
                e.Handled = true;
                if (metadata.Parent is LinearLayout panel)
                {
                    panel.FocusableInTouchMode = true;
                    panel.RequestFocus();
                }
            }
        };
        var textWidth = (int)Math.Ceiling(field.Paint!.MeasureText(time));
        var fieldWidth = Math.Max(ui.Unit(74), textWidth + field.PaddingLeft + field.PaddingRight);
        metadata.AddView(field, fieldWidth, -1);
    }
}
