using System.Globalization;
using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ScenePropertyEditor(WorkbenchScreen screen, JsonObject clip, JsonObject property,
    EditingTimestamp? selectedKey, Action<EditingTimestamp?> selectKey)
{
    private WorkbenchUi Ui => screen.Ui;
    private JsonObject[] Keys => property.Rows("keys").ToArray();

    internal View Build()
    {
        var panel = Ui.Stack();
        panel.SetPadding(0, Ui.Unit(5), 0, Ui.Unit(5));
        if (property.Flag("ordered"))
        {
            BuildTransforms(panel);
            return panel;
        }
        var keys = Keys;
        var key = selectedKey.HasValue
            ? keys.FirstOrDefault(item => EditingTimestamp.From(item["time"]).CompareTo(selectedKey.Value) == 0)
            : null;
        if ((key?["values"] ?? property["values"]) is not JsonArray values || values.Count == 0)
        {
            return panel;
        }
        var fields = new EditText[values.Count];
        var inputs = new AdaptiveCards(Ui, 68, 64);
        for (var index = 0; index < values.Count; index++)
        {
            var name = OrderedTransformEditor.ComponentName(values.Count == 4, values.Count, index);
            var column = Ui.Stack();
            column.AddView(Ui.Label(Ui.L(name), 11));
            var field = Field(name, values[index]?.ToString() ?? "");
            if (index == 0)
            {
                field.Id = Resource.Id.scene_animation_value;
            }
            fields[index] = field;
            column.AddView(field, -1, Ui.Unit(42));
            inputs.AddView(column);
        }
        panel.AddView(inputs, -1, -2);

        JsonArray ReadValues() => new(fields.Select(field => (JsonNode?)JsonValue.Create(Number(field))).ToArray());

        Func<JsonArray>? readCurves = null;
        var keyDetails = key == null ? null : KeyDetails(key, values.Count, out readCurves);
        var actions = Ui.Stack(true);
        panel.AddView(Ui.Strip(actions));
        var applyKey = Ui.Button(key == null ? "添加关键帧" : "更新关键帧", () =>
        {
            var request = Target();
            request["values"] = ReadValues();
            var time = key == null ? PlayheadTime(keys) : EditingTimestamp.From(key["time"]);
            request["time"] = time.Write();
            if (readCurves != null)
            {
                request["curves"] = readCurves();
            }
            Ui.Command("sceneProperty", request);
            if (key == null)
            {
                selectKey(time);
            }
        }, true);
        applyKey.Id = key == null ? Resource.Id.scene_animation_add_key : Resource.Id.scene_animation_update_key;
        actions.AddView(applyKey);
        if (key != null)
        {
            actions.AddView(Ui.Button("更多", () => Ui.Choose("关键帧",
            [
                ("返回播放头编辑", () => selectKey(null)),
                ("删除关键帧", () => ChangeKey("sceneRemoveKey", key))
            ]), symbol: "⋯"));
        }
        else if (keys.Length == 0)
        {
            if (property.Text("property") != "PATH_PROGRESS")
            {
                actions.AddView(Ui.Button("设为基础值", () =>
                {
                    var request = Target();
                    request["values"] = ReadValues();
                    Ui.Command("sceneProperty", request);
                }));
            }
            actions.AddView(Ui.Button("新增有序变换", () => ShowTransform(null), symbol: "＋"));
        }

        if (keys.Length > 0)
        {
            var strip = Ui.Stack(true);
            foreach (var item in keys)
            {
                var time = EditingTimestamp.From(item["time"]);
                var selected = item == key;
                var button = Ui.Button((selected ? "◆ " : "◇ ") + time.Display(), () =>
                {
                    screen.Host.Seek(time.Seconds);
                    selectKey(time);
                }, selected);
                button.Typeface = Typeface.Monospace;
                button.Selected = selected;
                strip.AddView(button);
            }
            panel.AddView(Ui.Strip(strip));
        }
        if (keyDetails != null)
        {
            panel.AddView(keyDetails, -1, -2);
        }
        return panel;
    }

    private View KeyDetails(JsonObject key, int components, out Func<JsonArray> readCurves)
    {
        var curves = key.Rows("curves").ToArray();
        var readers = new List<Func<JsonObject>>(components);
        var group = Ui.Stack();
        var details = Ui.Stack();
        details.Id = Resource.Id.scene_animation_key_details;
        var phone = Ui.Activity.Resources!.Configuration!.SmallestScreenWidthDp < 600;
        if (phone)
        {
            details.Visibility = ViewStates.Gone;
            group.AddView(Ui.Button("插值与时间", () =>
            {
                details.Visibility = details.Visibility == ViewStates.Visible ? ViewStates.Gone : ViewStates.Visible;
            }));
        }
        group.AddView(details, -1, -2);
        for (var index = 0; index < components; index++)
        {
            var curve = curves.ElementAtOrDefault(index);
            var mode = curve.Text("interpolation", "LINEAR");
            var row = Ui.Stack(true);
            var name = OrderedTransformEditor.ComponentName(components == 4, components, index);
            row.AddView(Ui.Label(Ui.L(name), 12), Ui.Unit(34), -1);
            var picker = Ui.Button(InterpolationLabel(mode), () => { });
            var exponent = Field("指数", curve.Text("exponent", "1"));
            exponent.Visibility = mode == "POWER" ? ViewStates.Visible : ViewStates.Gone;
            picker.Click += (_, _) => Ui.Choose("插值", OrderedTransformEditor.Interpolations.Select(item =>
                (item.Label, (Action)(() =>
                {
                    mode = item.Value;
                    picker.Text = Ui.L(item.Label);
                    exponent.Visibility = item.Value == "POWER" ? ViewStates.Visible : ViewStates.Gone;
                }))));
            readers.Add(() =>
            {
                var value = curve?.DeepClone().AsObject() ?? new JsonObject();
                value["interpolation"] = mode;
                if (mode == "POWER")
                {
                    value["exponent"] = Number(exponent);
                }
                return value;
            });
            row.AddView(picker, WorkbenchUi.Grow(true));
            row.AddView(exponent, Ui.Unit(72), -1);
            details.AddView(row, -1, Ui.Unit(42));
        }
        var timing = Ui.Stack(true);
        var original = EditingTimestamp.From(key["time"]);
        var target = Field("目标时间", original.Display());
        timing.AddView(target, WorkbenchUi.Grow(true));
        timing.AddView(Ui.Button("移动", () =>
        {
            var destination = EditingTimestamp.Parse(target.Text ?? "");
            if (destination.CompareTo(original) == 0)
            {
                return;
            }
            var (begin, end) = ClipBounds();
            if (destination.CompareTo(begin) < 0 || destination.CompareTo(end) > 0)
            {
                throw new FormatException("目标时间必须在片段内。");
            }
            ChangeKey("sceneMoveKey", key, destination);
        }));
        details.AddView(timing, -1, Ui.Unit(44));
        readCurves = () => new(readers.Select(read => (JsonNode?)read()).ToArray());
        return group;
    }

    private void BuildTransforms(LinearLayout panel)
    {
        var transforms = property.Rows("operations").ToArray();
        for (var index = 0; index < transforms.Length; index++)
        {
            var transform = transforms[index];
            var position = index;
            var start = EditingTimestamp.From(transform["start"]).Display();
            var end = EditingTimestamp.From(transform["end"]).Display();
            var mode = Ui.L(OrderedTransformEditor.ModeLabel(transform.Text("mode")));
            var item = Ui.Button($"{mode} · {start} – {end}", () => ShowTransform(transform));
            item.SetSingleLine(true);
            item.Ellipsize = TextUtils.TruncateAt.End;
            item.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
            var row = Ui.Stack(true);
            row.AddView(item, WorkbenchUi.Grow(true));
            row.AddView(Ui.IconButton("更多", "more", () =>
            {
                var options = new List<(string, Action)>();
                if (position > 0)
                {
                    options.Add(("上移", () => Change("sceneMoveTransform", transform, position - 1)));
                }
                if (position + 1 < transforms.Length)
                {
                    options.Add(("下移", () => Change("sceneMoveTransform", transform, position + 1)));
                }
                options.Add(("删除变换", () => Ui.Confirm("删除变换", () => Change("sceneRemoveTransform", transform))));
                Ui.Choose("有序变换", options);
            }, Ui.Foreground), Ui.Unit(44), -1);
            panel.AddView(row, -1, Ui.Unit(42));
        }
        panel.AddView(Ui.Button("新增有序变换", () => ShowTransform(null)));

        void Change(string command, JsonObject transform, int? index = null)
        {
            var request = Target();
            request["operationId"] = transform.Text("id");
            request["index"] = index;
            Ui.Command(command, request);
        }
    }

    private EditingTimestamp PlayheadTime(JsonObject[] keys)
    {
        var (start, end) = ClipBounds();
        var seconds = Math.Clamp(screen.Host.PositionSeconds, start.Seconds, end.Seconds);
        foreach (var key in keys)
        {
            var time = EditingTimestamp.From(key["time"]);
            if (time.Seconds == seconds)
            {
                return time;
            }
        }
        if (seconds == start.Seconds)
        {
            return start;
        }
        return seconds == end.Seconds ? end : EditingTimestamp.FromSeconds(seconds);
    }

    private (EditingTimestamp Start, EditingTimestamp End) ClipBounds() =>
        (EditingTimestamp.From(clip["start"]), EditingTimestamp.From(clip["end"]));

    private void ChangeKey(string command, JsonObject key, EditingTimestamp? destination = null)
    {
        var request = Target();
        request["time"] = key["time"]!.DeepClone();
        if (destination is { } time)
        {
            request["newTime"] = time.Write();
        }
        Ui.Command(command, request);
        if (destination is { } moved)
        {
            screen.Host.Seek(moved.Seconds);
        }
        selectKey(null);
    }

    private void ShowTransform(JsonObject? transform)
    {
        new OrderedTransformEditor(screen, property, Target(), transform).Show();
    }

    private JsonObject Target()
    {
        var request = new JsonObject { ["layerId"] = clip.Text("id") };
        foreach (var field in new[] { "property", "state", "rangeId", "nodeId" })
        {
            if (property[field] is { } value)
            {
                request[field] = value.DeepClone();
            }
        }
        return request;
    }

    private EditText Field(string name, string value)
    {
        var field = new EditText(Ui.Activity)
        {
            Text = value,
            TextSize = 13,
            Typeface = Typeface.Monospace,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            ContentDescription = Ui.L(name)
        };
        field.SetTextColor(Ui.Foreground);
        field.SetPadding(Ui.Unit(6), 0, Ui.Unit(6), 0);
        field.Background = Ui.Background(Ui.Panel, 6, true);
        field.SetSingleLine(true);
        field.SetSelectAllOnFocus(true);
        return field;
    }

    private static double Number(EditText field)
    {
        if (double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
        {
            return value;
        }
        throw new FormatException("请输入有效的数值。");
    }

    private static string InterpolationLabel(string value) =>
        OrderedTransformEditor.Interpolations.FirstOrDefault(item => item.Value == value).Label ?? "插值";
}
