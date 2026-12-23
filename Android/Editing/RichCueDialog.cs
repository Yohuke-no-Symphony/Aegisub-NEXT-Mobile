using Android.App;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class RichCueDialog(WorkbenchScreen screen, JsonObject initial, RichSubtitleDraft draft)
{
    private WorkbenchUi Ui => screen.Ui;
    private readonly string id = initial.Text("id");
    private readonly string projectId = screen.Host.State.Text("id");
    private JsonObject Cue => screen.Host.State.Rows("tracks").SelectMany(t => t.Rows("cues")).FirstOrDefault(c => c.Text("id") == id)
        ?? throw new InvalidOperationException("请选择字幕");
    private SubtitleSelectionEditText text = null!;
    private KaraokeTimingEditor karaoke = null!;
    private LinearLayout visualStates = null!;
    private readonly List<Java.Lang.Object> renderedSpans = [];
    private JsonObject Projected => draft.Projection ?? Cue;
    private bool formatting;
    private string? visual;
    private Action? refreshFormatControls;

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
        if (text.IsComposing)
        {
            return;
        }
        if (draft.Text is { } value)
        {
            options["draftText"] = value;
            draft.Attach(options);
        }
        Ui.Command(kind, options);
        draft.Clear();
        FormatText();
        RefreshVisualModes();
    }

    private void SaveDraft()
    {
        text.FinishComposition();
        if (draft.Text == null || text.IsComposing)
        {
            return;
        }
        Apply("replaceText", new() { ["text"] = draft.Text });
        karaoke.Refresh();
    }

    private void EditTiming()
    {
        var cue = Cue;
        var start = EditingTimestamp.From(cue["start"]);
        var end = EditingTimestamp.From(cue["end"]);
        Ui.Fields("起止时间", [("开始", start.Display()), ("结束", end.Display())], values =>
        {
            var nextStart = start.ParseEdit(values[0]);
            var nextEnd = end.ParseEdit(values[1]);
            SaveDraft();
            if (nextStart.CompareTo(start) == 0 && nextEnd.CompareTo(end) == 0)
            {
                return;
            }
            Ui.Command("updateTiming", new()
            {
                ["id"] = id,
                ["start"] = nextStart.Write(),
                ["end"] = nextEnd.Write()
            });
            karaoke.Refresh();
        });
    }

    internal void Show()
    {
        WorkbenchForm? form = null;
        form = new(Ui, "字幕详情", "subtitle_details", close: "完成", onClose: () =>
        {
            SaveDraft();
            if (!text.IsComposing)
            {
                form!.Dismiss();
            }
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
        text = new SubtitleSelectionEditText(Ui.Activity)
        {
            Id = Resource.Id.subtitle_rich_text,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences,
            Text = Projected.Text("text"),
            TextSize = 19,
            Gravity = GravityFlags.Top,
            ContentDescription = Ui.L("正文")
        };
        SelectText(draft.Selection.Start, draft.Selection.Length);
        text.SetMinLines(3);
        text.SetPadding(Ui.Unit(8), Ui.Unit(6), Ui.Unit(8), Ui.Unit(6));
        text.SetBackgroundColor(Color.Transparent);
        text.SetTextColor(Ui.Foreground);
        var editing = Ui.Stack();
        editing.SetPadding(Ui.Unit(6), Ui.Unit(1), Ui.Unit(6), Ui.Unit(1));
        editing.Background = Ui.Background(Ui.Inset, 8, true);
        editing.AddView(FormatControls(), -1, Ui.Unit(44));
        editing.AddView(Ui.Separator(), -1, Ui.Unit(1));
        editing.AddView(text, -1, -2);
        body.AddView(editing, -1, -2);
        FormatText();
        var selection = Ui.Stack(true);
        var selectionLabel = Ui.Label(Ui.L("无选区时，格式用于后续输入。"), 11);
        var save = Ui.Button("保存正文", SaveDraft);
        selection.AddView(selectionLabel, WorkbenchUi.Grow(true));
        var selectAll = Ui.Button("全选", () => text.SetSelection(0, text.Length()));
        selectAll.Id = Resource.Id.subtitle_rich_select_all;
        selection.AddView(selectAll);
        selection.AddView(save);
        body.AddView(selection, -1, Ui.Unit(44));
        var timing = Ui.Stack(true);
        timing.AddView(Ui.Button("起止时间", EditTiming));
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
                ? Ui.L("无选区时，格式用于后续输入。")
                : string.Format(CultureInfo.CurrentCulture, Ui.L("已选 %lld 个字符").Replace("%lld", "{0}", StringComparison.Ordinal),
                    StringInfo.ParseCombiningCharacters(source.Substring(range.Start, range.Length)).Length);
            save.Visibility = draft.Text == null ? ViewStates.Gone : ViewStates.Visible;
            selectAll.Enabled = source.Length > 0 && range.Length != source.Length;
            selectAll.Alpha = selectAll.Enabled ? 1f : .45f;
            refreshFormatControls?.Invoke();
            karaoke.FollowText();
        }
        text.SelectionChanged += () =>
        {
            if (!formatting)
            {
                draft.Select(Range());
                UpdateSelection();
            }
        };
        text.TrackEdits((value, start, length) =>
        {
            if (formatting)
            {
                return;
            }
            try
            {
                draft.Change(screen.Host, Cue, value, start, length);
            }
            catch (Exception error)
            {
                Ui.Error(error.Message);
            }
            FormatText();
            UpdateSelection();
        });
        body.ViewDetachedFromWindow += (_, _) => karaoke.Stop();
        UpdateSelection();
        return body;
    }

    private View FormatControls()
    {
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        var buttonSize = WorkbenchToolbarButton.Size(Ui);
        var spacing = WorkbenchToolbarButton.Spacing(Ui);
        var sizes = ToolbarToolTip.Attach(Ui, Ui.Button("字号", anchor => Ui.Menu(anchor, SizeOptions())));
        sizes.Id = Resource.Id.subtitle_rich_font_size;
        var font = ToolbarToolTip.Attach(Ui, Ui.Button("字体", PickFont));
        font.Id = Resource.Id.subtitle_rich_font;
        font.SetSingleLine(true);
        font.Ellipsize = TextUtils.TruncateAt.End;
        font.SetMaxWidth(Ui.Unit(135));
        var properties = ToolbarToolTip.Attach(Ui, Ui.Button("文字格式", anchor => Ui.Menu(anchor, FormatSelection())));
        properties.Id = Resource.Id.subtitle_rich_properties;
        var clear = Ui.ToolbarButton("清除格式", "eraser", () => Span(null));
        var traits = new Dictionary<string, WorkbenchToolbarButton>(StringComparer.Ordinal);
        AddTrait("粗体", "bold", Resource.Id.subtitle_rich_bold);
        AddTrait("斜体", "italic", Resource.Id.subtitle_rich_italic);
        AddTrait("下划线", "underline", Resource.Id.subtitle_rich_underline);
        AddTrait("删除线", "strikethrough", Resource.Id.subtitle_rich_strikethrough);
        row.AddView(font);
        row.AddView(sizes);
        row.AddView(properties);
        row.AddView(clear, buttonSize, buttonSize);
        row.AddView(new View(Ui.Activity), WorkbenchUi.Grow(true));
        var showInlineTools = false;
        var more = Ui.ToolbarButton("更多格式", "more", anchor =>
        {
            var options = new List<WorkbenchMenuItem>();
            if (!showInlineTools)
            {
                if (visual == null)
                {
                    options.Add(new("字体", PickFont));
                    options.Add(new("字号", Children: SizeOptions));
                }
                options.Add(new("文字格式", Children: FormatSelection));
                options.Add(new("清除格式", () => Span(null)));
            }
            options.Add(new("动画", Icon: "diamond", Children: screen.SceneActions));
            Ui.Menu(anchor, options);
        });
        more.Id = Resource.Id.subtitle_rich_more;
        row.AddView(more, buttonSize, buttonSize);
        refreshFormatControls = Refresh;
        row.LayoutChange += (_, e) =>
        {
            if (e.Right - e.Left != e.OldRight - e.OldLeft)
            {
                Refresh();
            }
        };
        return row;

        void AddTrait(string title, string key, int id)
        {
            var button = Ui.ToolbarButton(title, key, () => Span(new() { [key] = !SelectedStyle().Flag(key) }));
            button.Id = id;
            traits.Add(key, button);
            row.AddView(button, new LinearLayout.LayoutParams(buttonSize, buttonSize) { MarginEnd = spacing });
        }

        void Refresh()
        {
            var normal = visual == null;
            var style = SelectedStyle();
            foreach (var (key, button) in traits)
            {
                button.Visibility = normal ? ViewStates.Visible : ViewStates.Gone;
                button.SetState(style.Flag(key), true);
            }
            font.Text = style.Text("fontFamily", Ui.L("字体"));
            var size = style["fontSize"];
            sizes.Text = size != null ? Ui.L("字号") + " " + size.Seconds().ToString("G", CultureInfo.CurrentCulture) : Ui.L("字号");
            var inlineWidth = ButtonWidth(properties) + buttonSize * 2;
            if (normal)
            {
                inlineWidth += traits.Count * (buttonSize + spacing) + Math.Min(ButtonWidth(font), Ui.Unit(135)) + ButtonWidth(sizes);
            }
            showInlineTools = row.Width >= inlineWidth;
            font.Visibility = sizes.Visibility = normal && showInlineTools ? ViewStates.Visible : ViewStates.Gone;
            properties.Visibility = clear.Visibility = showInlineTools ? ViewStates.Visible : ViewStates.Gone;

        }

        static int ButtonWidth(TextView button) => Math.Max(button.MinimumWidth,
            (int)Math.Ceiling(button.Paint!.MeasureText(button.Text ?? "")) + button.PaddingLeft + button.PaddingRight);
    }

    private void PickFont()
    {
        CurrentStyleEditor.PickFont(Ui, SelectedStyle().Text("fontFamily"), family => Span(new() { ["fontFamily"] = family }));
    }

    private IEnumerable<WorkbenchMenuItem> SizeOptions()
    {
        var current = SelectedStyle().Number("fontSize");
        var options = new[] { 16, 24, 32, 40, 48, 52, 64, 80, 96, 120 }
            .Select(size => new WorkbenchMenuItem(size.ToString(CultureInfo.CurrentCulture), () => Span(new() { ["fontSize"] = size }), current == size)).ToList();
        options.Add(new("自定字号…", () => Ui.Prompt("字号", SelectedStyle().Text("fontSize"), value =>
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var size) ||
                !double.IsFinite(size) || size is < .01 or > 4096)
            {
                throw new FormatException(Ui.L("请输入有效数值。"));
            }
            Span(new() { ["fontSize"] = size });
        })));
        return options;
    }

    private void SelectText(int start, int length)
    {
        var size = text.Length();
        text.SetSelection(Math.Clamp(start, 0, size), Math.Clamp(start + length, 0, size));
    }

    private void RefreshVisualModes()
    {
        visualStates.RemoveAllViews();
        var states = Ui.Stack(true);
        foreach (var (label, mode) in new (string, string?)[] { ("正文", null), ("演唱前", "INACTIVE"), ("高亮后", "ACTIVE") })
        {
            var button = Ui.Button(label, () =>
            {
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

    private void PickVisualPreset(View anchor)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var project = screen.Host.State.Rows("tracks").SelectMany(track => track.Rows("cues"))
            .Where(cue => cue["style"] != null && cue.Text("styleName") is { Length: > 0 } name && names.Add(name))
            .Select(cue => (Name: cue.Text("styleName"), Id: "project:" + cue.Text("id")));
        var available = project.Concat(screen.Host.State.Rows("stylePresets")
            .Select(style => (Name: style.Text("name"), Id: style.Text("id")))).ToArray();
        var presets = new List<(string, Action)>
        {
            (visual == "ACTIVE" ? "默认高亮" : "继承正文", () => ApplyVisualPreset(null))
        };
        var currentId = Cue.Text("karaokePresetId");
        if (currentId.Length > 0 && !available.Any(preset => string.Equals(preset.Id, currentId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preset.Id, "project:" + currentId, StringComparison.OrdinalIgnoreCase)))
        {
            presets.Add((Cue.Text("karaokePresetName"), () => ApplyVisualPreset("current")));
        }
        presets.AddRange(available.Select(preset => (preset.Name, (Action)(() => ApplyVisualPreset(preset.Id)))));
        Ui.Menu(anchor, presets.Select((preset, index) => new WorkbenchMenuItem(preset.Item1, preset.Item2,
            index == 0 ? currentId.Length == 0 : preset.Item1 == Cue.Text("karaokePresetName"))));
    }

    private void ApplyVisualPreset(string? preset)
    {
        var (start, length) = Range();
        if (length == 0)
        {
            Span(preset == null ? null : screen.Host.Query(new()
            {
                ["kind"] = "subtitleInsertionPreset", ["id"] = id, ["presetId"] = preset
            }));
            return;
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
        if (text.IsComposing)
        {
            return;
        }
        var cue = Projected;
        var content = cue.Text("text");
        formatting = true;
        try
        {
            if (text.Text != content)
            {
                text.Text = content;
                SelectText(draft.Selection.Start, draft.Selection.Length);
            }
            UpdateSpans(text.EditableText!, cue, content);
        }
        finally
        {
            formatting = false;
        }
        refreshFormatControls?.Invoke();
    }

    private void UpdateSpans(IEditable styled, JsonObject cue, string content)
    {
        // Keep the input connection, selection and native undo stack intact.
        foreach (var item in renderedSpans)
        {
            styled.RemoveSpan(item);
            item.Dispose();
        }
        renderedSpans.Clear();
        var size = Math.Max(1, cue["style"].Number("fontSize", 20));
        var scale = Math.Min(1, 20 / size);
        text.TextSize = (float)(size * scale);
        text.Typeface = Typeface.Create(cue["style"].Text("fontFamily", "sans-serif"), TypefaceStyle.Normal);
        foreach (var span in cue.Rows("inlineStyles"))
        {
            RenderSpan(styled, span, span["style"] as JsonObject, scale);
        }
        if (visual != null)
        {
            if (visual == "ACTIVE")
            {
                RenderSpan(styled, new() { ["startIndex"] = 0, ["length"] = content.Length },
                    cue["karaokeHighlightStyle"] as JsonObject, scale);
            }
            foreach (var span in cue.Rows("karaokeStyleSpans"))
            {
                RenderSpan(styled, span, span[visual.ToLowerInvariant()] as JsonObject, scale);
            }
        }
    }

    private void RenderSpan(IEditable styled, JsonObject span, JsonObject? style, double scale)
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
        void Add(Java.Lang.Object item)
        {
            styled.SetSpan(item, start, end, SpanTypes.ExclusiveExclusive);
            renderedSpans.Add(item);
        }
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
            Add(new AbsoluteSizeSpan((int)Math.Clamp(style.Number("fontSize") * scale, 1, 120), true));
        }
    }

    private IEnumerable<WorkbenchMenuItem> FormatSelection()
    {
        return Style(Ui, SelectedStyle(), Span, includeTypesetting: visual == null);
    }

    private JsonObject? RangeStyle(string key)
    {
        var cue = Projected;
        var (start, length) = Range();
        if (length == 0 && draft.InsertionStyle[key] is JsonObject pending)
        {
            return pending;
        }
        start = Math.Min(start, Math.Max(0, cue.Text("text").Length - 1));
        var spans = cue.Rows(key == "body" ? "inlineStyles" : "karaokeStyleSpans");
        return spans.FirstOrDefault(span => start >= span.Number("startIndex") &&
            start < span.Number("startIndex") + span.Number("length"))?[key == "body" ? "style" : key] as JsonObject;
    }

    private JsonObject SelectedStyle()
    {
        var cue = Projected;
        var style = cue["style"]?.DeepClone().AsObject() ?? new();
        Overlay(style, RangeStyle("body"));
        if (visual == "ACTIVE")
        {
            Overlay(style, cue["karaokeHighlightStyle"] as JsonObject);
        }
        if (visual != null)
        {
            Overlay(style, RangeStyle(visual.ToLowerInvariant()));
        }
        return style;
    }

    private static void Overlay(JsonObject style, JsonObject? patch)
    {
        if (patch != null)
        {
            foreach (var (key, value) in patch)
            {
                style[key] = value?.DeepClone();
            }
        }
    }

    private void Span(JsonObject? style)
    {
        var (start, length) = Range();
        if (style != null && (style["shadowX"] != null || style["shadowY"] != null))
        {
            var current = SelectedStyle();
            style["shadowX"] ??= current.Number("shadowX");
            style["shadowY"] ??= current.Number("shadowY");
        }
        if (length == 0)
        {
            var key = visual?.ToLowerInvariant() ?? "body";
            var pending = style != null ? RangeStyle(key)?.DeepClone().AsObject() ?? new() : new JsonObject();
            Overlay(pending, style);
            draft.InsertionStyle[key] = pending;
            refreshFormatControls?.Invoke();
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

    private static IEnumerable<WorkbenchMenuItem> Style(WorkbenchUi ui, JsonObject? style, Action<JsonObject> apply, bool includeTypesetting = true)
    {
        var properties = new (string Key, string Label, string Type)[]
        {
            ("fontFamily", "字体", "font"), ("fontSize", "字号", "number"), ("colorHex", "填充颜色", "color"),
            ("bold", "粗体", "bool"), ("italic", "斜体", "bool"), ("underline", "下划线", "bool"), ("strikethrough", "删除线", "bool"),
            ("outlineWidth", "描边宽度", "number"), ("outlineColorHex", "描边颜色", "color"), ("letterSpacing", "字距", "number"),
            ("fillBlur", "填充模糊", "number"), ("outlineBlur", "描边模糊", "number"), ("shadowX", "阴影 X", "number"),
            ("shadowY", "阴影 Y", "number"), ("shadowBlur", "阴影模糊", "number"), ("shadowColorHex", "阴影颜色", "color"),
        };
        foreach (var prop in properties.Where(prop => includeTypesetting ||
            prop.Key is not ("fontFamily" or "fontSize" or "letterSpacing" or "bold" or "italic" or "underline" or "strikethrough"))
        )
        {
            var label = ui.L(prop.Label) + "   " + style.Text(prop.Key);
            yield return new(label, () => ApplyProperty(prop), prop.Type == "bool" && style.Flag(prop.Key));
        }

        void ApplyProperty((string Key, string Label, string Type) prop)
        {
            var patch = new JsonObject();
            if (prop.Type == "bool")
            {
                patch[prop.Key] = !style.Flag(prop.Key);
                apply(patch);
            }
            else if (prop.Type == "font")
            {
                CurrentStyleEditor.PickFont(ui, style.Text(prop.Key), family => apply(new() { [prop.Key] = family }));
            }
            else if (prop.Type == "color")
            {
                var fallback = prop.Key == "colorHex" ? "#FFFFFF" : prop.Key == "shadowColorHex" ? "#00000000" : "#000000";
                SubtitleColorPicker.Show(ui, prop.Label, style.Text(prop.Key, fallback), fallback, color => apply(new() { [prop.Key] = color }));
            }
            else
            {
                ui.Prompt(prop.Label, style.Text(prop.Key), value =>
                {
                    patch[prop.Key] = prop.Type == "number" ? JsonValue.Create(double.Parse(value, CultureInfo.InvariantCulture)) : JsonValue.Create(value);
                    apply(patch);
                });
            }
        }
    }

}
