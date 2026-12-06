using Android.App;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class RichCueDialog(WorkbenchScreen screen, JsonObject initial, Func<string?>? existingDraft = null,
    Action<string>? updateDraft = null)
{
    private WorkbenchUi Ui => screen.Ui;
    private readonly string id = initial.Text("id");
    private readonly string projectId = screen.Host.State.Text("id");
    private JsonObject Cue => screen.Host.State.Rows("tracks").SelectMany(t => t.Rows("cues")).FirstOrDefault(c => c.Text("id") == id)
        ?? throw new InvalidOperationException("请选择字幕");
    private SubtitleSelectionEditText text = null!;
    private KaraokeTimingEditor karaoke = null!;
    private LinearLayout visualStates = null!;
    private bool formatting;
    private string? visual;

    private (int Start, int Length) Range()
    {
        var a = Math.Max(0, text.SelectionStart);
        var b = Math.Max(0, text.SelectionEnd);
        return (Math.Min(a, b), Math.Abs(b - a));
    }

    private void Apply(string kind, JsonObject? options = null)
    {
        if (screen.Host.State.Text("id") != projectId)
        {
            throw new InvalidOperationException("请选择字幕");
        }
        options ??= new();
        options["id"] = id;
        if (text.Text != Cue.Text("text"))
        {
            options["draftText"] = text.Text ?? "";
        }
        Ui.Command(kind, options);
        FormatText();
        RefreshVisualModes();
        updateDraft?.Invoke(Cue.Text("text"));
    }

    private void SaveDraft()
    {
        if (Cue.Text("text") == text.Text)
        {
            return;
        }
        Apply("replaceText", new() { ["text"] = text.Text ?? "" });
        karaoke.Refresh();
    }

    internal void Show()
    {
        WorkbenchForm? form = null;
        form = new(Ui, "字幕详情", "subtitle_details", close: "完成", onClose: () =>
        {
            SaveDraft();
            form!.Dismiss();
        });
        form.Rows.SetPadding(0, 0, 0, 0);
        form.Rows.AddView(Content());
        form.Closed += () => karaoke.Stop();
        form.Show();
    }

    internal View Content()
    {
        var body = Ui.Stack();
        body.SetPadding(Ui.Unit(12), Ui.Unit(6), Ui.Unit(12), Ui.Unit(10));
        visualStates = Ui.Stack();
        body.AddView(visualStates);
        var tools = Ui.Stack(true);
        tools.AddView(Ui.Button("文字格式", FormatSelection));
        tools.AddView(Ui.Button("清除格式", () => Span(null)));
        tools.AddView(Ui.Button("动画", screen.InspectScene));
        body.AddView(Ui.Strip(tools));
        text = new SubtitleSelectionEditText(Ui.Activity)
        {
            Text = Cue.Text("text"),
            TextSize = 19,
            Gravity = GravityFlags.Top,
            ContentDescription = Ui.L("正文")
        };
        text.SetMinLines(3);
        body.AddView(text);
        FormatText();
        var selection = Ui.Stack(true);
        var selectionLabel = Ui.Label(Ui.L("选择文字后可调整格式或新增计时。"), 11);
        var save = Ui.Button("保存正文", SaveDraft);
        selection.AddView(selectionLabel, WorkbenchUi.Grow(true));
        selection.AddView(Ui.Button("全选", () => text.SetSelection(0, text.Length())));
        selection.AddView(save);
        body.AddView(selection, -1, Ui.Unit(44));
        var timing = Ui.Stack(true);
        timing.AddView(Ui.Button("起止时间", () => Ui.Fields("起止时间",
            [("开始", EditingTimestamp.From(Cue["start"]).Display()), ("结束", EditingTimestamp.From(Cue["end"]).Display())], v =>
            {
                SaveDraft();
                Ui.Command("updateTiming", new()
                {
                    ["id"] = id,
                    ["start"] = EditingTimestamp.Parse(v[0]).Write(),
                    ["end"] = EditingTimestamp.Parse(v[1]).Write()
                });
                karaoke.Refresh();
            })));
        timing.AddView(Ui.Button("在播放头拆分字幕", () => Apply("splitSubtitle", new() { ["time"] = EditingTimestamp.FromSeconds(screen.Host.PositionSeconds).Write() })));
        timing.AddView(Ui.Button("试听", () => screen.Host.Perform("audition", new() { ["start"] = Cue["start"].Seconds(), ["end"] = Cue["end"].Seconds() })));
        body.AddView(Ui.Strip(timing));
        karaoke = new(Ui, () => Cue, () => text.Text ?? "", Range, SelectText, SaveDraft, Apply);
        body.AddView(karaoke.Inline());
        RefreshVisualModes();
        void UpdateSelection()
        {
            if (formatting)
            {
                return;
            }
            var range = Range();
            var source = text.Text ?? "";
            selectionLabel.Text = range.Length == 0 || range.Start > source.Length - range.Length
                ? Ui.L("选择文字后可调整格式或新增计时。")
                : string.Format(CultureInfo.CurrentCulture, Ui.L("已选 %lld 个字符").Replace("%lld", "{0}", StringComparison.Ordinal),
                    StringInfo.ParseCombiningCharacters(source.Substring(range.Start, range.Length)).Length);
            save.Visibility = source == Cue.Text("text") ? ViewStates.Gone : ViewStates.Visible;
            karaoke.FollowText();
        }
        text.SelectionChanged += UpdateSelection;
        text.TextChanged += (_, _) =>
        {
            if (!formatting)
            {
                updateDraft?.Invoke(text.Text ?? "");
                UpdateSelection();
            }
        };
        if (existingDraft?.Invoke() is { } draft && draft != Cue.Text("text"))
        {
            text.Text = draft;
        }
        body.ViewDetachedFromWindow += (_, _) => karaoke.Stop();
        UpdateSelection();
        return body;
    }

    private void SelectText(int start, int length)
    {
        var size = text.Length();
        text.SetSelection(Math.Clamp(start, 0, size), Math.Clamp(start + length, 0, size));
    }

    private void RefreshVisualModes()
    {
        visualStates.RemoveAllViews();
        if (!Cue.Rows("karaoke").Any())
        {
            if (visual != null)
            {
                visual = null;
                FormatText();
            }
            return;
        }
        var states = Ui.Stack(true);
        foreach (var (label, mode) in new (string, string?)[] { ("正文", null), ("演唱前", "INACTIVE"), ("高亮后", "ACTIVE") })
        {
            var button = Ui.Button(label, () =>
            {
                SaveDraft();
                visual = mode;
                FormatText();
                RefreshVisualModes();
            }, visual == mode);
            button.Background = Ui.Background(mode == visual ? Ui.Inset : Ui.Panel, false);
            states.AddView(button, WorkbenchUi.Grow(true));
        }
        visualStates.AddView(states, -1, Ui.Unit(42));
        if (visual != null)
        {
            visualStates.AddView(Ui.Button("高亮样式预设", PickVisualPreset));
        }
    }

    private void PickVisualPreset()
    {
        var presets = screen.Host.State.Rows("stylePresets")
            .Select(style => (style.Text("name"), (Action)(() => ApplyVisualPreset(style.Text("id"))))).ToList();
        if (Cue["karaokePresetId"] != null)
        {
            presets.Insert(0, (Cue.Text("karaokePresetName"), () => ApplyVisualPreset("current")));
        }
        presets.Add(("清除格式", () => ApplyVisualPreset(null)));
        Ui.Choose("高亮样式预设", presets);
    }

    private void ApplyVisualPreset(string? preset)
    {
        var (start, length) = Range();
        if (length == 0 && (visual != "ACTIVE" || preset == null))
        {
            (start, length) = (0, text.Length());
        }
        Apply("applyKaraokePreset", new()
        {
            ["startIndex"] = start,
            ["length"] = length,
            ["karaokeState"] = visual,
            ["presetId"] = preset
        });
    }

    private void FormatText()
    {
        var bounds = Range();
        var content = Cue.Text("text");
        var styled = new SpannableStringBuilder(content);
        foreach (var span in Cue.Rows("inlineStyles"))
        {
            RenderSpan(styled, span, span["style"] as JsonObject);
        }
        if (visual != null)
        {
            if (visual == "ACTIVE")
            {
                RenderSpan(styled, new() { ["startIndex"] = 0, ["length"] = content.Length },
                    Cue["karaokeHighlightStyle"] as JsonObject);
            }
            foreach (var span in Cue.Rows("karaokeStyleSpans"))
            {
                RenderSpan(styled, span, span[visual.ToLowerInvariant()] as JsonObject);
            }
        }
        formatting = true;
        try
        {
            text.SetText(styled, TextView.BufferType.Editable);
            SelectText(bounds.Start, bounds.Length);
        }
        finally
        {
            formatting = false;
        }
    }

    private void RenderSpan(SpannableStringBuilder styled, JsonObject span, JsonObject? style)
    {
        if (style == null)
        {
            return;
        }
        var start = (int)span.Number("startIndex");
        var end = start + (int)span.Number("length");
        if (start < 0 || end > styled.Length() || end <= start)
        {
            return;
        }
        void Add(Java.Lang.Object item) => styled.SetSpan(item, start, end, SpanTypes.ExclusiveExclusive);
        if (style["colorHex"] != null)
        {
            Add(new ForegroundColorSpan(WorkbenchUi.FromCss(style.Text("colorHex"), "#FFFFFF")));
        }
        if (style.Flag("bold") || style.Flag("italic"))
        {
            Add(new StyleSpan(style.Flag("bold") && style.Flag("italic") ? TypefaceStyle.BoldItalic : style.Flag("bold") ? TypefaceStyle.Bold : TypefaceStyle.Italic));
        }
        if (style.Flag("strikethrough"))
        {
            Add(new StrikethroughSpan());
        }
        if (style.Flag("underline"))
        {
            Add(new UnderlineSpan());
        }
        if (style["fontFamily"] != null)
        {
            Add(new TypefaceSpan(style.Text("fontFamily")));
        }
        if (style["fontSize"] != null)
        {
            Add(new AbsoluteSizeSpan((int)Math.Clamp(style.Number("fontSize"), 6, 72), true));
        }
    }

    private void FormatSelection()
    {
        var range = Range();
        var style = Cue.Rows("inlineStyles").FirstOrDefault(s => range.Start >= s.Number("startIndex") && range.Start < s.Number("startIndex") + s.Number("length"))?["style"] ?? Cue["style"];
        Style(Ui, style as JsonObject, Span);
    }

    private void Span(JsonObject? style)
    {
        var (start, length) = Range();
        if (length == 0 && visual != null)
        {
            (start, length) = (0, text.Length());
        }
        if (length == 0)
        {
            Ui.Error(Ui.L("请选择文字"));
            return;
        }
        var args = new JsonObject { ["startIndex"] = start, ["length"] = length };
        if (visual != null)
        {
            args["karaokeState"] = visual;
        }
        if (style != null)
        {
            args["style"] = style;
        }
        Apply("editSubtitleSpan", args);
    }

    internal static void Style(WorkbenchUi ui, JsonObject? style, Action<JsonObject> apply)
    {
        var properties = new (string Key, string Label, string Type)[]
        {
            ("fontFamily", "字体", "string"), ("fontSize", "字号", "number"), ("colorHex", "文字颜色", "string"),
            ("bold", "粗体", "bool"), ("italic", "斜体", "bool"), ("underline", "下划线", "bool"), ("strikethrough", "删除线", "bool"),
            ("outlineWidth", "描边宽度", "number"), ("outlineColorHex", "描边色", "string"), ("letterSpacing", "字距", "number"),
            ("fillBlur", "填充模糊", "number"), ("outlineBlur", "描边模糊", "number"), ("shadowX", "阴影 X", "number"),
            ("shadowY", "阴影 Y", "number"), ("shadowBlur", "阴影模糊", "number"), ("shadowColorHex", "阴影色", "string"),
            ("position", "位置", "position")
        };
        ui.Choose("文字格式", properties.Select(prop => (ui.L(prop.Label) + "   " + style.Text(prop.Key), (Action)(() =>
        {
            var patch = new JsonObject();
            if (prop.Type == "bool")
            {
                patch[prop.Key] = !style.Flag(prop.Key);
                apply(patch);
            }
            else if (prop.Type == "position")
            {
                ui.Choose("位置", new[] { "TOP_LEFT", "TOP_CENTER", "TOP_RIGHT", "MIDDLE_LEFT", "MIDDLE_CENTER", "MIDDLE_RIGHT", "BOTTOM_LEFT", "BOTTOM_CENTER", "BOTTOM_RIGHT" }
                    .Select(v => (v, (Action)(() =>
                    {
                        patch[prop.Key] = v;
                        apply(patch);
                    }))));
            }
            else
            {
                ui.Prompt(prop.Label, style.Text(prop.Key), value =>
                {
                    patch[prop.Key] = prop.Type == "number" ? JsonValue.Create(double.Parse(value, CultureInfo.InvariantCulture)) : JsonValue.Create(value);
                    apply(patch);
                });
            }
        }))));
    }

}
