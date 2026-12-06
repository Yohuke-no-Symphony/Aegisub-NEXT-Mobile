using Android.App;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class RichCueDialog(WorkbenchScreen screen, JsonObject initial)
{
    private WorkbenchUi Ui => screen.Ui;
    private readonly string id = initial.Text("id");
    private JsonObject Cue => screen.Host.State.Rows("tracks").SelectMany(t => t.Rows("cues")).FirstOrDefault(c => c.Text("id") == id) ?? initial;
    private EditText text = null!;
    private string? visual;
    private JsonObject CurrentTime(double seconds) => WorkbenchData.Time(seconds);
    private (int Start, int Length) Range()
    {
        var a = Math.Max(0, text.SelectionStart);
        var b = Math.Max(0, text.SelectionEnd);
        return (Math.Min(a, b), Math.Abs(b - a));
    }

    private void Apply(string kind, JsonObject? options = null)
    {
        options ??= new();
        options["id"] = id;
        if (text.Text != Cue.Text("text"))
        {
            options["draftText"] = text.Text ?? "";
        }
        Ui.Command(kind, options);
        FormatText();
    }

    internal void Show()
    {
        var body = Ui.Stack();
        body.SetPadding(Ui.Unit(12), Ui.Unit(4), Ui.Unit(12), 0);
        text = new EditText(Ui.Activity)
        {
            Text = Cue.Text("text"),
            TextSize = 19,
            Gravity = GravityFlags.Top,
            ContentDescription = Ui.L("正文")
        };
        text.SetMinLines(3);
        body.AddView(text);
        FormatText();
        var tools = Ui.Stack(true);
        tools.AddView(Ui.Button("文字格式", () => FormatSelection()));
        tools.AddView(Ui.Button("清除格式", () => Span(null)));
        tools.AddView(Ui.Button("卡拉 OK", Karaoke));
        tools.AddView(Ui.Button("动画", screen.InspectScene));
        body.AddView(Ui.Strip(tools));
        var timing = Ui.Stack(true);
        timing.AddView(Ui.Button("起止时间", () => Ui.Fields("起止时间",
            [("开始", WorkbenchData.Clock(Cue["start"].Seconds())), ("结束", WorkbenchData.Clock(Cue["end"].Seconds()))], v =>
            Ui.Command("updateTiming", new()
            {
                ["id"] = id,
                ["start"] = CurrentTime(WorkbenchData.ParseTime(v[0])),
                ["end"] = CurrentTime(WorkbenchData.ParseTime(v[1]))
            }))));
        timing.AddView(Ui.Button("在播放头拆分字幕", () => Apply("splitSubtitle", new() { ["time"] = CurrentTime(screen.Host.PositionSeconds) })));
        timing.AddView(Ui.Button("试听", () => screen.Host.Perform("audition", new() { ["start"] = Cue["start"].Seconds(), ["end"] = Cue["end"].Seconds() })));
        body.AddView(Ui.Strip(timing));
        var dialog = new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L("字幕详情"))!.SetView(Ui.Scroll(body))!
            .SetNegativeButton(Ui.L("关闭"), (_, _) =>
            {
            })!.SetPositiveButton(Ui.L("应用"), (_, _) =>
            {
            })!.Show()!;
        dialog.GetButton((int)Android.Content.DialogButtonType.Positive)!.Click += (_, _) => Ui.Run(() =>
        {
            if (Cue.Text("text") != text.Text)
            {
                Ui.Command("replaceText", new()
                {
                    ["id"] = id,
                    ["text"] = text.Text ?? ""
                });
            }
            dialog.Dismiss();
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
            foreach (var span in Cue.Rows("karaokeStyleSpans"))
            {
                RenderSpan(styled, span, span[visual.ToLowerInvariant()] as JsonObject);
            }
        }
        text.SetText(styled, TextView.BufferType.Editable);
        text.SetSelection(Math.Min(content.Length, bounds.Start), Math.Min(content.Length, bounds.Start + bounds.Length));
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

    private void Karaoke()
    {
        var parts = Cue.Rows("karaoke").ToArray();
        var options = new List<(string, Action)>
        {
            ("卡拉 OK", () => Apply("toggleKaraoke", new() { ["isEnabled"] = parts.Length == 0 })),
            ("自动分组", () => Apply("generateKaraokeTiming")),
            ("添加计时组", () =>
            {
                var range = Range();
                Ui.Fields("添加计时组", [("开始", "0"), ("结束", "0.5")], v => Apply("createKaraokeClip", new() { ["startIndex"] = range.Start, ["length"] = range.Length, ["start"] = CurrentTime(WorkbenchData.ParseTime(v[0])), ["end"] = CurrentTime(WorkbenchData.ParseTime(v[1])) }));
            }),
            ("延迟开始", () => Ui.Prompt("延迟开始", "0", v => Apply("karaokeLeadingDelay", new() { ["start"] = CurrentTime(WorkbenchData.ParseTime(v)) }))),
            ("正文", () => visual = null), ("演唱前", () => visual = "INACTIVE"), ("高亮后", () => visual = "ACTIVE")
        };
        if (visual != null)
        {
            options.Add(("高亮样式预设", () => Ui.Choose("高亮样式预设", screen.Host.State.Rows("stylePresets").Select(s =>
                (s.Text("name"), (Action)(() =>
                {
                    var r = Range();
                    Apply("applyKaraokePreset", new()
                    {
                        ["presetId"] = s.Text("id"),
                        ["karaokeState"] = visual,
                        ["startIndex"] = r.Start,
                        ["length"] = r.Length
                    });
                }))))));
        }
        foreach (var (part, i) in parts.Select((p, i) => (p, i)))
        {
            var source = text.Text ?? "";
            var start = (int)Math.Clamp(part.Number("startIndex"), 0, source.Length);
            var length = (int)Math.Clamp(part.Number("length"), 0, source.Length - start);
            options.Add((WorkbenchData.Clock(part["start"].Seconds()) + "  " + source.Substring(start, length), () => KaraokePart(parts, i)));
        }
        Ui.Choose("卡拉 OK", options);
    }

    private void KaraokePart(JsonObject[] parts, int index)
    {
        var part = parts[index];
        var partId = part.Text("id");
        var offset = Cue["animationOffset"].Seconds();
        var start = Math.Max(0, part["start"].Seconds() - offset);
        var end = Math.Max(start, part["end"].Seconds() - offset);
        var options = new List<(string, Action)>
        {
            ("起止时间", () => Ui.Fields("起止时间", [("开始", WorkbenchData.Clock(start)), ("结束", WorkbenchData.Clock(end))], v =>
                Apply("updateKaraokeClip", new() { ["karaokeClipId"] = partId, ["start"] = CurrentTime(WorkbenchData.ParseTime(v[0])), ["end"] = CurrentTime(WorkbenchData.ParseTime(v[1])) }))),
            ("试听", () => screen.Host.Perform("audition", new() { ["start"] = Cue["start"].Seconds() + start, ["end"] = Cue["start"].Seconds() + end })),
            ("拆分", () => Apply("splitKaraokeClip", new() { ["karaokeClipId"] = partId })),
            ("删除", () => Apply("removeKaraokeClip", new() { ["karaokeClipId"] = partId }))
        };
        if (index + 1 < parts.Length)
        {
            options.Add(("与下一组合并", () => Apply("mergeKaraokeClips", new() { ["karaokeClipId"] = partId, ["secondId"] = parts[index + 1].Text("id") })));
        }
        foreach (var (title, kind) in new[] { ("整段高亮", "STEP"), ("渐进高亮", "SWEEP"), ("描边高亮", "OUTLINE_STEP") })
        {
            options.Add((title, () => Apply("karaokeHighlightKind", new() { ["karaokeClipId"] = partId, ["highlightKind"] = kind })));
        }
        Ui.Choose("计时组", options);
    }
}
