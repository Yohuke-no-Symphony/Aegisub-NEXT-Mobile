using System.Text.Json.Nodes;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class KaraokeTimingInspector(WorkbenchUi ui, JsonObject cue, KaraokeTimingWord[] words,
    KaraokeTimingWord word, bool linked, Action<string, JsonObject?> apply)
{
    internal void Show(View owner, View anchor)
    {
        var offset = EditingTimestamp.From(cue["animationOffset"]);
        var startTime = word.Start - offset;
        var endTime = word.End - offset;
        var length = word.End - word.Start;
        var body = ui.Stack();
        body.SetPadding(ui.Unit(15), ui.Unit(6), ui.Unit(15), ui.Unit(10));
        body.AddView(ui.Label(ui.L("编辑计时组"), 16, true));
        var start = Field(body, "相对起点", startTime.Display());
        var end = Field(body, "相对终点", endTime.Display());
        var duration = Field(body, "时长", length.Display());
        var editsDuration = false;
        end.TextChanged += (_, _) => editsDuration = false;
        duration.TextChanged += (_, _) => editsDuration = true;
        var highlight = ui.Stack(true);
        highlight.AddView(ui.Label(ui.L("高亮方式")), WorkbenchUi.Grow(true));
        var options = new (string Label, string Kind)[]
        {
            ("整段高亮", "STEP"), ("渐进高亮", "SWEEP"), ("描边高亮", "OUTLINE_STEP")
        };
        body.AddView(highlight);
        var delayTime = words.MinBy(item => item.Start)!.Start - offset;
        var delay = Field(body, "句前留白", delayTime.Display());
        var target = new int[2];
        var origin = new int[2];
        anchor.GetLocationOnScreen(target);
        owner.GetLocationOnScreen(origin);
        var dialog = new WorkbenchPopup(ui, owner, ui.Scroll(body),
            (target[0] - origin[0] + anchor.Width / 2f, target[1] - origin[1] + anchor.Height / 2f));
        var currentKind = options.FirstOrDefault(option => option.Kind == word.HighlightKind).Label ?? "高亮方式";
        var kind = word.HighlightKind;
        var choice = ui.Button(currentKind, anchor => ui.Menu(anchor, options.Select(option =>
            new WorkbenchMenuItem(option.Label, () =>
            {
                apply("karaokeHighlightKind", new() { ["karaokeClipId"] = word.Id, ["highlightKind"] = option.Kind });
                kind = option.Kind;
                ((TextView)anchor).Text = ui.L(option.Label);
            }, option.Kind == kind))));
        highlight.AddView(choice);
        body.AddView(ui.Button("设置句前留白", () =>
        {
            var time = delayTime.ParseEdit(delay.Text);
            if ((time + offset).Numerator < 0)
            {
                throw new InvalidOperationException("请输入有效的句前留白时间。");
            }
            apply("karaokeLeadingDelay", new() { ["start"] = time.Write() });
            dialog.Dismiss();
        }));
        body.AddView(ui.Button("删除计时组", () =>
        {
            apply("removeKaraokeClip", new() { ["karaokeClipId"] = word.Id });
            dialog.Dismiss();
        }));
        var footer = ui.Stack(true);
        footer.AddView(ui.Button("关闭", dialog.Dismiss), WorkbenchUi.Grow(true));
        footer.AddView(ui.Button("应用计时", () =>
        {
            var nextStart = startTime.ParseEdit(start.Text);
            if ((nextStart + offset).Numerator < 0)
            {
                throw new InvalidOperationException("计时起点不能早于内容原点。");
            }
            var patch = new JsonObject { ["karaokeClipId"] = word.Id, ["linked"] = linked };
            if (nextStart.CompareTo(startTime) != 0)
            {
                patch["start"] = nextStart.Write();
            }
            if (editsDuration)
            {
                var nextDuration = length.ParseEdit(duration.Text);
                if (nextDuration.Numerator <= 0)
                {
                    throw new InvalidOperationException("计时结束须晚于开始。");
                }
                if (nextDuration.CompareTo(length) != 0)
                {
                    patch["time"] = nextDuration.Write();
                }
            }
            else
            {
                var nextEnd = endTime.ParseEdit(end.Text);
                if (nextEnd.CompareTo(nextStart) <= 0)
                {
                    throw new InvalidOperationException("计时结束须晚于开始。");
                }
                if (nextEnd.CompareTo(endTime) != 0)
                {
                    patch["end"] = nextEnd.Write();
                }
            }
            if (patch.Count > 2)
            {
                apply("updateKaraokeClip", patch);
            }
            dialog.Dismiss();
        }, true), WorkbenchUi.Grow(true));
        body.AddView(footer, -1, ui.Unit(44));
        dialog.Show(ui.Unit(335), ui.Unit(390), () => { }, editable: true);
    }

    private EditText Field(LinearLayout body, string label, string value)
    {
        var row = ui.Stack(true);
        row.AddView(ui.Label(ui.L(label)), WorkbenchUi.Grow(true));
        var field = new EditText(ui.Activity)
        {
            Text = value,
            TextSize = 15,
            Typeface = Android.Graphics.Typeface.Monospace,
            Gravity = GravityFlags.End | GravityFlags.CenterVertical,
            ContentDescription = ui.L(label)
        };
        field.SetSingleLine(true);
        row.AddView(field, ui.Unit(145), ui.Unit(43));
        body.AddView(row, -1, ui.Unit(43));
        return field;
    }
}
