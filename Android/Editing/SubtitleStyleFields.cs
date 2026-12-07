using System.Globalization;
using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleStyleFields(WorkbenchUi ui, JsonNode? style, JsonObject draft, Action? changed = null,
    IEnumerable<string>? libraryFonts = null)
{
    private readonly Dictionary<string, (double Lower, double Upper)> limits = [];

    internal void AddTo(LinearLayout fields)
    {
        Section(fields, "字体");
        var family = ui.Stack(true);
        var font = TextField("字体", "fontFamily", "sans-serif");
        family.AddView(font, new LinearLayout.LayoutParams(0, -2, 1));
        family.AddView(ui.Button("搜索字体", () => CurrentStyleEditor.PickFont(ui, font.Text, name => font.Text = name, libraryFonts), symbol: "⌕"));
        fields.AddView(family);
        var traits = ui.Stack(true);
        Trait(traits, "粗体", "bold", "B");
        Trait(traits, "斜体", "italic", "I");
        Trait(traits, "下划线", "underline", "U");
        Trait(traits, "删除线", "strikethrough", "S");
        fields.AddView(traits);
        NumberGrid(fields, [("字号", "fontSize", "64", .01, 4096), ("字距", "letterSpacing", "0", -4096, 4096)]);

        Section(fields, "填充与描边");
        ColorField(fields, "填充", "colorHex", "#FFFFFF");
        ColorField(fields, "描边", "outlineColorHex", "#000000");
        NumberGrid(fields, [("描边宽度", "outlineWidth", "2", 0, 4096), ("填充模糊", "fillBlur", "0", 0, 512),
            ("描边模糊", "outlineBlur", "0", 0, 512)]);
        Section(fields, "阴影");
        ColorField(fields, "阴影颜色", "shadowColorHex", "#00000099");
        NumberGrid(fields, [("水平位移", "shadowX", "2", -1e9, 1e9), ("垂直位移", "shadowY", "2", -1e9, 1e9),
            ("阴影模糊", "shadowBlur", "2", 0, 512)]);
        Section(fields, "布局与位置");
        Alignment(fields);
    }

    internal JsonObject CaptureChanges()
    {
        var patch = new JsonObject();
        foreach (var item in draft)
        {
            if (limits.TryGetValue(item.Key, out var bounds))
            {
                if ((!double.TryParse(item.Value?.ToString(), NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                    && !double.TryParse(item.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) || !double.IsFinite(value))
                {
                    throw new FormatException("请输入有效的数值。");
                }
                patch[item.Key] = Math.Clamp(value, bounds.Lower, bounds.Upper);
            }
            else
            {
                patch[item.Key] = item.Value?.DeepClone();
            }
        }
        if (patch.ContainsKey("shadowX") || patch.ContainsKey("shadowY"))
        {
            patch["shadowX"] ??= style.Number("shadowX", 2);
            patch["shadowY"] ??= style.Number("shadowY", 2);
        }
        return patch;
    }

    internal void Section(LinearLayout target, string label)
    {
        var heading = ui.Label(ui.L(label), 14, true);
        heading.SetPadding(0, ui.Unit(14), 0, ui.Unit(4));
        target.AddView(heading);
        target.AddView(ui.Separator(), -1, ui.Unit(1));
    }

    private EditText TextField(string label, string key, string fallback)
    {
        var field = new EditText(ui.Activity)
        {
            Text = draft.Text(key, style.Text(key, fallback)),
            TextSize = 14,
            ContentDescription = ui.L(label),
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions
        };
        field.SetTextColor(ui.Foreground);
        field.SetSingleLine(true);
        field.TextChanged += (_, _) =>
        {
            draft[key] = field.Text?.Trim() ?? "";
            changed?.Invoke();
        };
        return field;
    }

    private void NumberGrid(LinearLayout target, (string Title, string Key, string Fallback, double Lower, double Upper)[] specs)
    {
        var grid = new AdaptiveCards(ui, 116, 61);
        foreach (var spec in specs)
        {
            limits[spec.Key] = (spec.Lower, spec.Upper);
            var item = ui.Stack();
            item.AddView(ui.Label(ui.L(spec.Title), 11));
            var field = TextField(spec.Title, spec.Key, spec.Fallback);
            field.InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned;
            field.Typeface = Typeface.Monospace;
            item.AddView(field, -1, ui.Unit(40));
            grid.AddView(item);
        }
        target.AddView(grid, -1, -2);
    }

    private void Trait(LinearLayout parent, string title, string key, string label)
    {
        var button = new ToggleButton(ui.Activity) { TextOn = label, TextOff = label, ContentDescription = ui.L(title) };
        button.Checked = draft.Flag(key, style.Flag(key));
        button.SetTextColor(ui.Foreground);
        button.CheckedChange += (_, e) =>
        {
            draft[key] = e.IsChecked;
            changed?.Invoke();
        };
        parent.AddView(button, ui.Unit(42), ui.Unit(36));
    }

    private void ColorField(LinearLayout parent, string label, string key, string fallback)
    {
        var row = ui.Stack(true);
        row.AddView(ui.Label(ui.L(label), 12), new LinearLayout.LayoutParams(0, -1, 1));
        var value = draft.Text(key, style.Text(key, fallback));
        var sample = new View(ui.Activity);
        sample.Background = ui.Background(WorkbenchUi.FromCss(value, fallback), 5);
        var button = ui.Button(label, () => ui.Prompt(label, draft.Text(key, value), color =>
        {
            color = color.Trim();
            if (color.Length is not (7 or 9) || color[0] != '#' || color[1..].Any(character => !Uri.IsHexDigit(character)))
            {
                throw new FormatException("请输入有效的颜色。");
            }
            draft[key] = color;
            sample.Background = ui.Background(WorkbenchUi.FromCss(color, fallback), 5);
            changed?.Invoke();
        }), symbol: "▧");
        row.AddView(sample, ui.Unit(27), ui.Unit(27));
        row.AddView(button, ui.Unit(38), -1);
        row.SetGravity(GravityFlags.CenterVertical);
        parent.AddView(row, -1, ui.Unit(38));
    }

    private void Alignment(LinearLayout parent)
    {
        var options = new (string Label, string Key, string Symbol)[]
        {
            ("左上", "TOP_LEFT", "↖"), ("上方", "TOP_CENTER", "↑"), ("右上", "TOP_RIGHT", "↗"),
            ("左中", "MIDDLE_LEFT", "←"), ("居中", "MIDDLE_CENTER", "○"), ("右中", "MIDDLE_RIGHT", "→"),
            ("左下", "BOTTOM_LEFT", "↙"), ("下方", "BOTTOM_CENTER", "↓"), ("右下", "BOTTOM_RIGHT", "↘")
        };
        var buttons = new List<(string Key, TextView View)>();
        var current = draft.Text("position", style.Text("position", "BOTTOM_CENTER"));
        for (var rowIndex = 0; rowIndex < 3; rowIndex++)
        {
            var row = ui.Stack(true);
            foreach (var option in options.Skip(rowIndex * 3).Take(3))
            {
                var button = ui.Button(option.Label, () =>
                {
                    current = option.Key;
                    draft["position"] = current;
                    UpdateSelection();
                    changed?.Invoke();
                }, symbol: option.Symbol);
                row.AddView(button, ui.Unit(36), ui.Unit(32));
                buttons.Add((option.Key, button));
            }
            parent.AddView(row, -1, ui.Unit(34));
        }
        UpdateSelection();
        void UpdateSelection()
        {
            foreach (var item in buttons)
            {
                item.View.Selected = item.Key == current;
                item.View.SetTextColor(item.View.Selected ? ui.Accent : ui.Foreground);
                item.View.Background = ui.Background(item.View.Selected ? WorkbenchUi.WithOpacity(ui.Accent, .18f) : ui.Inset, 4);
            }
        }
    }

}
