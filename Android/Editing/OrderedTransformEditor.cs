using System.Globalization;
using System.Text.Json.Nodes;
using Android.App;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class OrderedTransformEditor(WorkbenchScreen screen, JsonObject property, JsonObject arguments, JsonObject? original)
{
    internal static IReadOnlyList<(string Label, string Value)> Interpolations { get; } =
    [
        ("保持", "HOLD"), ("线性", "LINEAR"), ("缓入", "EASE_IN"), ("缓出", "EASE_OUT"),
        ("缓入缓出", "EASE_IN_OUT"), ("指数", "POWER")
    ];
    private WorkbenchUi Ui => screen.Ui;

    internal void Show()
    {
        if (screen.Clip is not { } clip)
        {
            return;
        }
        var layerId = clip.Text("id");
        var clipStart = clip["start"].Seconds();
        var clipEnd = clip["end"].Seconds();
        var position = Math.Clamp(screen.Host.PositionSeconds, clipStart, clipEnd);
        var originalStart = original != null ? EditingTimestamp.From(original["start"]) : EditingTimestamp.FromSeconds(position);
        var originalEnd = original != null ? EditingTimestamp.From(original["end"]) : EditingTimestamp.FromSeconds(Math.Min(clipEnd, position + 1));
        var initial = (original?["values"] ?? property["values"])!.AsArray();
        var mode = original.Text("mode", "INTERPOLATE_TO");
        var componentMask = (int)original.Number("componentMask");
        var isColor = initial.Count == 4;
        var canMultiply = isColor || property.Text("property") == "FONT_SIZE";
        var all = (1 << initial.Count) - 1;
        var curve = original?["curve"];
        var interpolation = curve.Text("interpolation", "LINEAR");
        var body = Ui.Stack();
        body.SetPadding(Ui.Unit(14), Ui.Unit(4), Ui.Unit(14), Ui.Unit(10));
        body.AddView(Ui.Label(Ui.L("时间"), 15, true));
        var start = Field(body, "开始时间", originalStart.Display());
        var end = Field(body, "结束时间", originalEnd.Display());
        body.AddView(Ui.Label(Ui.L("目标值"), 15, true));
        var chooseMode = Ui.Button(ModeLabel(mode), () => { });
        if (canMultiply)
        {
            body.AddView(chooseMode);
        }
        var fields = new EditText[initial.Count];
        var rows = new LinearLayout[initial.Count];
        var checks = new CheckBox?[initial.Count];
        var refreshing = false;
        for (var index = 0; index < initial.Count; index++)
        {
            var component = index;
            var label = ComponentName(isColor, initial.Count, component);
            var row = Ui.Stack(true);
            rows[index] = row;
            if (initial.Count > 1)
            {
                var check = new CheckBox(Ui.Activity) { Text = label };
                check.SetTextColor(Ui.Foreground);
                var bit = 1 << component;
                check.Checked = componentMask == 0 || (componentMask & bit) != 0;
                check.CheckedChange += (_, e) =>
                {
                    if (refreshing)
                    {
                        return;
                    }
                    var previous = componentMask == 0 ? all : componentMask;
                    var next = e.IsChecked ? previous | bit : previous & ~bit;
                    if (next == 0)
                    {
                        check.Checked = true;
                    }
                    else
                    {
                        componentMask = next == all ? 0 : next;
                    }
                };
                checks[index] = check;
                row.AddView(check, WorkbenchUi.Grow(true));
            }
            else
            {
                row.AddView(Ui.Label(Ui.L(label)), WorkbenchUi.Grow(true));
            }
            fields[index] = NumberField(label, initial[index]?.ToString() ?? "0");
            row.AddView(fields[index], Ui.Unit(124), Ui.Unit(44));
            body.AddView(row, -1, Ui.Unit(44));
        }
        void RefreshMode()
        {
            refreshing = true;
            var colorMultiplier = isColor && mode == "MULTIPLY_BY";
            for (var index = 0; index < rows.Length; index++)
            {
                rows[index].Visibility = colorMultiplier && index != 3 ? ViewStates.Gone : ViewStates.Visible;
                if (checks[index] is { } check)
                {
                    check.Enabled = !colorMultiplier;
                    check.Checked = componentMask == 0 || (componentMask & (1 << index)) != 0;
                }
            }
            chooseMode.Text = Ui.L(ModeLabel(mode));
            refreshing = false;
        }
        void SetMode(string next)
        {
            if (mode == next)
            {
                return;
            }
            mode = next;
            if (mode == "MULTIPLY_BY")
            {
                if (isColor)
                {
                    for (var index = 0; index < 3; index++)
                    {
                        fields[index].Text = "1";
                    }
                    componentMask = 8;
                }
                else
                {
                    fields[0].Text = "1";
                }
            }
            RefreshMode();
        }
        chooseMode.Click += (_, _) => Ui.Menu(chooseMode, new WorkbenchMenuItem[]
        {
            new("插值到目标值", () => SetMode("INTERPOLATE_TO"), mode == "INTERPOLATE_TO"),
            new("乘以系数", () => SetMode("MULTIPLY_BY"), mode == "MULTIPLY_BY")
        });
        RefreshMode();

        body.AddView(Ui.Label(Ui.L("插值"), 15, true));
        var custom = Toggle(body, "自定义曲线", curve != null);
        var acceleration = Field(body, "加速指数", original.Text("acceleration", "1"));
        var customFields = Ui.Stack();
        var picker = Ui.Button(Interpolations.FirstOrDefault(item => item.Value == interpolation).Label ?? "插值", () => { });
        customFields.AddView(picker);
        var exponent = Field(customFields, "指数", curve.Text("exponent", "1"));
        var curveStart = Field(customFields, "曲线起点", curve.Text("start", "0"));
        var curveEnd = Field(customFields, "曲线终点", curve.Text("end", "1"));
        var reverse = Toggle(customFields, "反向曲线", curve.Flag("reverse"));
        body.AddView(customFields);
        void RefreshCurve()
        {
            customFields.Visibility = custom.Checked ? ViewStates.Visible : ViewStates.Gone;
            ((View)acceleration.Parent!).Visibility = custom.Checked ? ViewStates.Gone : ViewStates.Visible;
            ((View)exponent.Parent!).Visibility = interpolation == "POWER" ? ViewStates.Visible : ViewStates.Gone;
            picker.Text = Ui.L(Interpolations.FirstOrDefault(item => item.Value == interpolation).Label ?? "插值");
        }
        picker.Click += (_, _) => Ui.Menu(picker, Interpolations.Select(item => new WorkbenchMenuItem(item.Label, () =>
        {
            interpolation = item.Value;
            RefreshCurve();
        }, item.Value == interpolation)));
        custom.CheckedChange += (_, _) => RefreshCurve();
        RefreshCurve();

        var dialog = new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L(original == null ? "新增有序变换" : "编辑有序变换"))!
            .SetView(Ui.Scroll(body))!.SetNegativeButton(Ui.L("取消"), (_, _) => { })!
            .SetPositiveButton(Ui.L("保存"), (_, _) => { })!.Show()!;
        var save = dialog.GetButton((int)Android.Content.DialogButtonType.Positive)!;
        save.Id = Resource.Id.scene_transform_save;
        save.Click += (_, _) => Ui.Run(() =>
        {
            if (screen.SelectedLayer != layerId)
            {
                throw new InvalidOperationException("片段已变更，请重新打开有序变换。");
            }
            var startTime = start.Text == originalStart.Display() ? originalStart : EditingTimestamp.Parse(start.Text ?? "");
            var endTime = end.Text == originalEnd.Display() ? originalEnd : EditingTimestamp.Parse(end.Text ?? "");
            if (startTime.CompareTo(endTime) >= 0)
            {
                throw new InvalidOperationException("请输入有效且递增的计时范围，并选择完整字符。");
            }
            var request = arguments.DeepClone().AsObject();
            request["operationId"] = original?.Text("id") ?? Guid.NewGuid().ToString();
            if (original == null || startTime.CompareTo(originalStart) != 0)
            {
                request["start"] = startTime.Write();
            }
            if (original == null || endTime.CompareTo(originalEnd) != 0)
            {
                request["end"] = endTime.Write();
            }
            request["values"] = new JsonArray(fields.Select(field => (JsonNode?)JsonValue.Create(Parse(field))).ToArray());
            request["componentMask"] = componentMask;
            request["mode"] = mode;
            if (custom.Checked)
            {
                request["curve"] = new JsonObject
                {
                    ["interpolation"] = interpolation,
                    ["exponent"] = interpolation == "POWER" ? Parse(exponent) : curve.Number("exponent", 1),
                    ["start"] = Parse(curveStart),
                    ["end"] = Parse(curveEnd),
                    ["reverse"] = reverse.Checked
                };
            }
            else
            {
                request["acceleration"] = Parse(acceleration);
                if (curve != null)
                {
                    request["clearCurve"] = true;
                }
            }
            Ui.Command(original == null ? "sceneAddTransform" : "sceneUpdateTransform", request);
            dialog.Dismiss();
        });
    }

    internal static string ModeLabel(string mode) => mode == "MULTIPLY_BY" ? "乘以系数" : "插值到目标值";

    internal static string ComponentName(bool color, int count, int component)
    {
        return color ? "RGBA"[component].ToString() : count == 1 ? "数值" : "XYZ"[component].ToString();
    }

    private EditText Field(LinearLayout container, string label, string value)
    {
        var row = Ui.Stack(true);
        row.AddView(Ui.Label(Ui.L(label)), WorkbenchUi.Grow(true));
        var field = NumberField(label, value);
        row.AddView(field, Ui.Unit(145), Ui.Unit(44));
        container.AddView(row, -1, Ui.Unit(44));
        return field;
    }

    private EditText NumberField(string label, string value)
    {
        var field = new EditText(Ui.Activity)
        {
            Text = value,
            TextSize = 15,
            Gravity = GravityFlags.End | GravityFlags.CenterVertical,
            Typeface = Android.Graphics.Typeface.Monospace,
            ContentDescription = Ui.L(label)
        };
        field.SetSingleLine(true);
        return field;
    }

    private Switch Toggle(LinearLayout container, string label, bool value)
    {
        var toggle = new Switch(Ui.Activity) { Text = Ui.L(label), Checked = value };
        toggle.SetTextColor(Ui.Foreground);
        container.AddView(toggle, -1, Ui.Unit(44));
        return toggle;
    }

    private static double Parse(EditText field)
    {
        if (!double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && !double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) || !double.IsFinite(value))
        {
            throw new FormatException("请输入有效的数值。");
        }
        return value;
    }
}
