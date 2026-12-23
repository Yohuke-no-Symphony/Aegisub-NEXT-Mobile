using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectInstancePanel(WorkbenchScreen screen, JsonObject clip, JsonObject effect,
    JsonObject draft, Action viewScript, Action removed)
{
    private WorkbenchUi Ui => screen.Ui;
    private string LayerId => clip.Text("id");
    private string EffectId => effect.Text("id");

    internal View Build()
    {
        var panel = Ui.Stack();
        var properties = Ui.Stack();
        properties.Background = Ui.Background(Ui.Inset, 8);
        properties.SetPadding(Ui.Unit(10), Ui.Unit(6), Ui.Unit(10), Ui.Unit(8));
        var header = Ui.Stack(true);
        var enabled = new Switch(Ui.Activity) { Text = Ui.L("启用"), Checked = draft.Flag("isEnabled", effect.Flag("isEnabled")) };
        enabled.SetTextColor(Ui.Foreground);
        enabled.CheckedChange += (_, e) => draft["isEnabled"] = e.IsChecked;
        header.AddView(enabled, WorkbenchUi.Grow(true));
        header.AddView(Ui.Button("预览", () =>
        {
            var position = clip["start"].Seconds() + effect["start"].Seconds() - clip["animationOffset"].Seconds();
            screen.Host.Seek(position);
            if (!screen.Host.IsPlaying)
            {
                screen.Host.TogglePlayback();
            }
        }, symbol: "▶"));
        header.AddView(Ui.Button("片段特效", anchor => Ui.Menu(anchor, new WorkbenchMenuItem[] {
            new("查看脚本", viewScript),
            new("移除当前实例", () => Ui.Confirm("移除当前实例", () =>
            {
                Ui.Command("removeEffect", new() { ["layerId"] = LayerId, ["effectId"] = EffectId });
                removed();
            }), Icon: "trash", Destructive: true)
        }), symbol: "⋯"));
        properties.AddView(header, -1, Ui.Unit(42));
        var offset = EditingTimestamp.From(clip["animationOffset"]);
        var originalStart = EditingTimestamp.From(effect["start"]);
        var originalEnd = EditingTimestamp.From(effect["end"]);
        var relativeStart = (originalStart - offset).Display();
        var relativeEnd = (originalEnd - offset).Display();
        var timing = new AdaptiveCards(Ui, 108, 64);
        Timing(timing, "片段内开始", "start", relativeStart);
        Timing(timing, "片段内结束", "end", relativeEnd);
        properties.AddView(timing, -1, -2);
        panel.AddView(properties, -1, -2);

        var values = draft["parameters"] as JsonObject ?? new JsonObject();
        draft["parameters"] ??= values;
        var parameters = effect.Rows("parameters").ToArray();
        if (parameters.Length > 0)
        {
            var parameterBox = Ui.Stack();
            parameterBox.Background = Ui.Background(Ui.Inset, 8);
            parameterBox.SetPadding(Ui.Unit(10), Ui.Unit(6), Ui.Unit(10), Ui.Unit(8));
            parameterBox.AddView(Ui.Label(Ui.L("脚本参数"), 14, true));
            foreach (var parameter in parameters)
            {
                parameterBox.AddView(Ui.Separator(), -1, Ui.Unit(1));
                Parameter(parameterBox, parameter, values);
            }
            panel.AddView(parameterBox, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Ui.Unit(6) });
        }
        var apply = Ui.Button("应用参数", () =>
        {
            var start = draft.Text("start", relativeStart);
            var end = draft.Text("end", relativeEnd);
            var patch = new JsonObject
            {
                ["layerId"] = LayerId,
                ["effectId"] = EffectId,
                ["isEnabled"] = enabled.Checked,
                ["start"] = (start == relativeStart ? originalStart : EditingTimestamp.Parse(start) + offset).Write(),
                ["end"] = (end == relativeEnd ? originalEnd : EditingTimestamp.Parse(end) + offset).Write()
            };
            var settings = new JsonObject();
            foreach (var parameter in parameters)
            {
                var key = parameter.Text("key");
                var original = parameter["value"];
                if (values[key] is not { } value || value.ToString() == Display(original))
                {
                    continue;
                }
                try
                {
                    settings[key] = Parse(original, value.ToString());
                }
                catch (FormatException error)
                {
                    throw new FormatException($"特效参数 {key} 的格式不正确。", error);
                }
            }
            if (settings.Count != 0)
            {
                patch["parameters"] = settings;
            }
            Ui.Command("updateEffect", patch);
            draft.Clear();
        }, true);
        apply.Id = Resource.Id.effects_apply_parameters;
        panel.AddView(apply, -1, Ui.Unit(44));
        return panel;
    }

    private void Timing(AdaptiveCards parent, string label, string key, string initial)
    {
        var container = Ui.Stack();
        container.AddView(Ui.Label(Ui.L(label), 11));
        var field = Field(label, draft.Text(key, initial));
        field.Typeface = Android.Graphics.Typeface.Monospace;
        field.TextChanged += (_, _) => draft[key] = field.Text ?? "";
        container.AddView(field, -1, Ui.Unit(39));
        parent.AddView(container);
    }

    private void Parameter(LinearLayout parent, JsonObject parameter, JsonObject changes)
    {
        var key = parameter.Text("key");
        var original = parameter["value"];
        if (original?.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            var toggle = new Switch(Ui.Activity) { Text = key, Checked = changes.Flag(key, original.GetValue<bool>()) };
            toggle.SetTextColor(Ui.Foreground);
            toggle.CheckedChange += (_, e) => changes[key] = e.IsChecked;
            parent.AddView(toggle, -1, Ui.Unit(41));
            return;
        }
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(Ui.Label(key, 13), new LinearLayout.LayoutParams(0, -2, 1));
        var display = changes.Text(key, Display(original));
        if (parameter.Text("kind") == "COLOR")
        {
            var swatch = new View(Ui.Activity);
            swatch.Background = Ui.Background(WorkbenchUi.FromCss(display, "#FFFFFF"), 5);
            row.AddView(swatch, Ui.Unit(24), Ui.Unit(24));
        }
        var field = Field(key, display);
        field.TextChanged += (_, _) => changes[key] = field.Text ?? "";
        row.AddView(field, Ui.Unit(144), Ui.Unit(43));
        parent.AddView(row, -1, Ui.Unit(43));
    }

    private EditText Field(string label, string value)
    {
        var view = new EditText(Ui.Activity)
        {
            Text = value,
            TextSize = 14,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            ContentDescription = Ui.L(label)
        };
        view.SetSingleLine(true);
        return view;
    }

    private static string Display(JsonNode? value)
    {
        if (value is JsonObject obj)
        {
            if (obj.ContainsKey("numerator"))
            {
                return EditingTimestamp.From(obj).Display();
            }
            if (obj.ContainsKey("x"))
            {
                return string.Join(", ", new[] { "x", "y", "z" }.Where(key => obj[key] != null).Select(key => obj.Text(key)));
            }
        }
        return value?.ToString() ?? "";
    }

    private static JsonNode? Parse(JsonNode? original, string text)
    {
        return original?.GetValueKind() switch
        {
            JsonValueKind.Number => JsonValue.Create(Finite(text)),
            JsonValueKind.True or JsonValueKind.False => JsonValue.Create(bool.Parse(text)),
            JsonValueKind.Object when original["numerator"] != null => EditingTimestamp.Parse(text).Write(),
            JsonValueKind.Object when original["x"] != null => Vector(original["z"] != null, text),
            _ => JsonValue.Create(text)
        };
    }

    private static double Finite(string text)
    {
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            throw new FormatException();
        }
        return number;
    }

    private static JsonObject Vector(bool z, string text)
    {
        var fields = text.Split(',');
        if (fields.Length != (z ? 3 : 2))
        {
            throw new FormatException();
        }
        var vector = new JsonObject { ["x"] = Finite(fields[0]), ["y"] = Finite(fields[1]) };
        if (z)
        {
            vector["z"] = Finite(fields[2]);
        }
        return vector;
    }
}
