using System.Text.Json.Nodes;
using Android.App;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class KaraokeTimingInspector(WorkbenchUi ui, JsonObject cue, KaraokeTimingWord[] words,
    KaraokeTimingWord word, bool linked, Action<string, JsonObject?> apply)
{
    internal void Show()
    {
        var offset = EditingTimestamp.From(cue["animationOffset"]);
        var startTime = word.Start - offset;
        var endTime = word.End - offset;
        var length = word.End - word.Start;
        var body = ui.Stack();
        body.SetPadding(ui.Unit(15), ui.Unit(6), ui.Unit(15), ui.Unit(10));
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
        var delay = Field(body, "句前留白", (words.MinBy(item => item.Start)!.Start - offset).Display());
        var dialog = new AlertDialog.Builder(ui.Activity).SetTitle(ui.L("编辑计时组"))!.SetView(ui.Scroll(body))!
            .SetNegativeButton(ui.L("关闭"), (_, _) => { })!.SetPositiveButton(ui.L("应用计时"), (_, _) => { })!.Show()!;
        var currentKind = options.FirstOrDefault(option => option.Kind == word.HighlightKind).Label ?? "高亮方式";
        var choice = ui.Button(currentKind, () => ui.Choose("高亮方式", options.Select(option =>
            (option.Label, (Action)(() =>
            {
                apply("karaokeHighlightKind", new() { ["karaokeClipId"] = word.Id, ["highlightKind"] = option.Kind });
                ((TextView)highlight.GetChildAt(1)!).Text = ui.L(option.Label);
            })))));
        highlight.AddView(choice);
        body.AddView(ui.Button("设置句前留白", () =>
        {
            var time = EditingTimestamp.Parse(delay.Text ?? "");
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
        var button = dialog.GetButton((int)Android.Content.DialogButtonType.Positive)!;
        button.Click += (_, _) => ui.Run(() =>
        {
            var nextStart = EditingTimestamp.Parse(start.Text ?? "");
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
                var nextDuration = EditingTimestamp.Parse(duration.Text ?? "");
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
                var nextEnd = EditingTimestamp.Parse(end.Text ?? "");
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
        });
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
