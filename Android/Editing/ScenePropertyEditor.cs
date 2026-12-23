using System.Globalization;
using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ScenePropertyEditor(WorkbenchScreen screen, JsonObject clip, JsonObject property,
    EditingTimestamp? selectedKey, Action<EditingTimestamp?> selectKey, bool detailsExpanded, Action<bool> expandDetails)
{
    private WorkbenchUi Ui => screen.Ui;
    private JsonObject[] Keys => property.Rows("keys").ToArray();

    internal void AddCurrentKey()
    {
        if (property["values"] is JsonArray values)
        {
            var request = Target();
            request["values"] = values.DeepClone();
            request["time"] = PlayheadTime(Keys).Write();
            Ui.Command("sceneProperty", request);
            selectKey(null);
        }
    }

    internal View Build()
    {
        var panel = Ui.Stack();
        panel.SetPadding(0, Ui.Unit(4), 0, Ui.Unit(4));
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
        var original = new string[values.Count];
        var inputs = new AdaptiveCards(Ui, 66, 53, fitItems: true);
        for (var index = 0; index < values.Count; index++)
        {
            var name = OrderedTransformEditor.ComponentName(values.Count == 4, values.Count, index);
            var column = Ui.Stack();
            var caption = Ui.Label(Ui.L(name), 11);
            caption.SetTextColor(Ui.Secondary);
            caption.SetPadding(0, 0, 0, 0);
            column.AddView(caption, -1, Ui.Unit(16));
            original[index] = values[index]?.GetValue<double>().ToString("0.#####", CultureInfo.InvariantCulture) ?? "";
            var field = Field(name, original[index]);
            if (index == 0)
            {
                field.Id = Resource.Id.scene_animation_value;
            }
            fields[index] = field;
            column.AddView(field, -1, Ui.Unit(34));
            inputs.AddView(column);
        }
        var valuesAndActions = Ui.Stack(true);
        valuesAndActions.SetGravity(GravityFlags.Bottom);
        valuesAndActions.AddView(inputs, new LinearLayout.LayoutParams(0, -2, 1) { RightMargin = Ui.Unit(6) });
        panel.AddView(valuesAndActions, -1, -2);

        JsonArray ReadValues() => new(fields.Select((field, index) => field.Text == original[index]
            ? values[index]?.DeepClone() : JsonValue.Create(Number(field))).ToArray());

        Func<JsonArray>? readCurves = null;
        var keyDetails = key == null ? null : KeyDetails(key, values.Count, out readCurves);
        var actions = Ui.Stack(true);
        valuesAndActions.AddView(actions, -2, Ui.Unit(44));
        var applyKey = Ui.IconButton(key == null ? "添加关键帧" : "更新关键帧", key == null ? "diamondAdd" : "diamondUpdate", () =>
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
        }, Ui.Foreground);
        applyKey.Id = key == null ? Resource.Id.scene_animation_add_key : Resource.Id.scene_animation_update_key;
        actions.AddView(applyKey, Ui.Unit(44), -1);
        var secondary = new List<(string Label, Action Select)>();
        if (key != null)
        {
            secondary.Add(("返回播放头编辑", () => selectKey(null)));
            secondary.Add(("删除关键帧", () => ChangeKey("sceneRemoveKey", key)));
        }
        else if (keys.Length == 0)
        {
            if (property.Text("property") != "PATH_PROGRESS")
            {
                secondary.Add(("设为基础值", () =>
                {
                    var request = Target();
                    request["values"] = ReadValues();
                    Ui.Command("sceneProperty", request);
                }));
            }
            secondary.Add(("新增有序变换", () => ShowTransform(null)));
        }
        if (secondary.Count > 0)
        {
            FrameLayout? more = null;
            more = Ui.IconButton("更多", "more", () => Ui.Menu(more!, secondary), Ui.Foreground);
            more.Id = Resource.Id.scene_animation_key_options;
            actions.AddView(more, Ui.Unit(44), -1);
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
                button.TextSize = 12;
                button.SetTextColor(selected ? Ui.Accent : Ui.Secondary);
                var outline = Ui.Background(Ui.Inset, 6);
                outline.SetStroke(Ui.Unit(1), selected ? Ui.Accent : Ui.Line);
                button.Background = outline;
                button.Selected = selected;
                strip.AddView(button, new LinearLayout.LayoutParams(-2, Ui.Unit(34)) { RightMargin = Ui.Unit(6) });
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
            details.Visibility = detailsExpanded ? ViewStates.Visible : ViewStates.Gone;
            var toggle = Ui.Button("插值与时间", () =>
            {
                var expanded = details.Visibility != ViewStates.Visible;
                details.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone;
                expandDetails(expanded);
            });
            toggle.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
            group.AddView(toggle, -1, Ui.Unit(40));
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
            picker.Click += (_, _) => Ui.Menu(picker, OrderedTransformEditor.Interpolations.Select(item =>
                new WorkbenchMenuItem(item.Label, () =>
                {
                    mode = item.Value;
                    picker.Text = Ui.L(item.Label);
                    exponent.Visibility = item.Value == "POWER" ? ViewStates.Visible : ViewStates.Gone;
                }, item.Value == mode)));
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
        var target = Field("目标时间", original.Display(), numeric: false);
        timing.AddView(target, WorkbenchUi.Grow(true));
        timing.AddView(Ui.Button("移动", () =>
        {
            var destination = original.ParseEdit(target.Text);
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
            IEnumerable<WorkbenchMenuItem> Options()
            {
                var options = new List<WorkbenchMenuItem>();
                if (position > 0)
                {
                    options.Add(new("上移", () => Change("sceneMoveTransform", transform, position - 1)));
                }
                if (position + 1 < transforms.Length)
                {
                    options.Add(new("下移", () => Change("sceneMoveTransform", transform, position + 1)));
                }
                options.Add(new("删除变换", () => Ui.Confirm("删除变换", () => Change("sceneRemoveTransform", transform)),
                    Icon: "trash", Destructive: true));
                return options;
            }
            Ui.ContextMenu(item, Options);
            row.AddView(Ui.IconButton("更多", "more", anchor => Ui.Menu(anchor, Options()), Ui.Foreground), Ui.Unit(44), -1);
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

    private EditText Field(string name, string value, bool numeric = true)
    {
        var field = new EditText(Ui.Activity)
        {
            TextSize = 12,
            Typeface = Typeface.Monospace,
            InputType = numeric ? InputTypes.ClassNumber | InputTypes.NumberFlagSigned | InputTypes.NumberFlagDecimal
                : InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            ImeOptions = Android.Views.InputMethods.ImeAction.Done,
            Text = value,
            ContentDescription = Ui.L(name)
        };
        field.SetTextColor(Ui.Foreground);
        field.SetPadding(Ui.Unit(7), 0, Ui.Unit(7), 0);
        var background = Ui.Background(WorkbenchDesign.Color("formCanvas", Ui.Dark), 5);
        background.SetStroke(Ui.Unit(1), WorkbenchDesign.Color("formSeparator", Ui.Dark));
        field.Background = background;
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
