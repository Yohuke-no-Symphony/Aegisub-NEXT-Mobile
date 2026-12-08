using System.Globalization;
using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleStyleFields(WorkbenchUi ui, JsonNode? style, JsonObject draft, IEnumerable<string>? libraryFonts = null)
{
    private readonly Dictionary<string, (double Lower, double Upper)> limits = [];
    private readonly Dictionary<string, JsonNode?> original = [];

    internal event Action? Changed;

    internal void AddTo(LinearLayout fields)
    {
        Section(fields, "字体");
        var family = ui.Stack(true);
        const string DEFAULT_FONT = "sans-serif";
        original["fontFamily"] = style.Text("fontFamily", DEFAULT_FONT);
        var font = TextField("字体", "fontFamily", DEFAULT_FONT);
        family.AddView(font, new LinearLayout.LayoutParams(0, -2, 1));
        family.AddView(ui.Button("搜索字体", () => CurrentStyleEditor.PickFont(ui, font.Text, name => font.Text = name, libraryFonts), symbol: "⌕"));
        fields.AddView(family);
        var traits = ui.Stack(true);
        Trait(traits, "粗体", "bold");
        Trait(traits, "斜体", "italic");
        Trait(traits, "下划线", "underline");
        Trait(traits, "删除线", "strikethrough");
        fields.AddView(traits);
        NumberGrid(fields, [("字号", "fontSize", 64, .01, 4096), ("字距", "letterSpacing", 0, -4096, 4096)]);

        Section(fields, "填充与描边");
        ColorField(fields, "填充", "colorHex", "#FFFFFF");
        ColorField(fields, "描边", "outlineColorHex", "#000000");
        NumberGrid(fields, [("描边宽度", "outlineWidth", 2, 0, 4096), ("填充模糊", "fillBlur", 0, 0, 512),
            ("描边模糊", "outlineBlur", 0, 0, 512)]);
        Section(fields, "阴影");
        ColorField(fields, "阴影颜色", "shadowColorHex", "#00000099");
        NumberGrid(fields, [("水平位移", "shadowX", 2, -1e9, 1e9), ("垂直位移", "shadowY", 2, -1e9, 1e9),
            ("阴影模糊", "shadowBlur", 2, 0, 512)]);
        Section(fields, "布局与位置");
        Alignment(fields);
    }

    internal JsonObject CaptureChanges(bool onlyChanged = false)
    {
        var patch = new JsonObject();
        foreach (var item in draft)
        {
            var value = item.Value?.DeepClone();
            if (limits.TryGetValue(item.Key, out var bounds))
            {
                var text = item.Value?.ToString();
                if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number)
                    && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) || !double.IsFinite(number))
                {
                    throw new FormatException("请输入有效的数值。");
                }
                value = JsonValue.Create(Math.Clamp(number, bounds.Lower, bounds.Upper));
            }
            if (!onlyChanged || !original.TryGetValue(item.Key, out var initialValue) || !JsonNode.DeepEquals(value, initialValue))
            {
                patch[item.Key] = value;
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
            Changed?.Invoke();
        };
        return field;
    }

    private void NumberGrid(LinearLayout target, (string Title, string Key, double Fallback, double Lower, double Upper)[] specs)
    {
        var grid = new AdaptiveCards(ui, 116, 61);
        foreach (var spec in specs)
        {
            limits[spec.Key] = (spec.Lower, spec.Upper);
            original[spec.Key] = style.Number(spec.Key, spec.Fallback);
            var item = ui.Stack();
            item.AddView(ui.Label(ui.L(spec.Title), 11));
            var field = TextField(spec.Title, spec.Key, spec.Fallback.ToString(CultureInfo.InvariantCulture));
            field.InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned;
            field.Typeface = Typeface.Monospace;
            item.AddView(field, -1, ui.Unit(40));
            grid.AddView(item);
        }
        target.AddView(grid, -1, -2);
    }

    private void Trait(LinearLayout parent, string title, string key)
    {
        var initial = style.Flag(key);
        original[key] = initial;
        var button = new WorkbenchToolbarButton(ui, title, key) { Checkable = true };
        button.SetState(draft.Flag(key, initial));
        button.Click += (_, _) =>
        {
            var selected = !button.Selected;
            button.SetState(selected);
            draft[key] = selected;
            Changed?.Invoke();
        };
        var size = WorkbenchToolbarButton.Size(ui);
        parent.AddView(button, new LinearLayout.LayoutParams(size, size)
        {
            MarginStart = parent.ChildCount == 0 ? 0 : WorkbenchToolbarButton.Spacing(ui)
        });
    }

    private void ColorField(LinearLayout parent, string label, string key, string fallback)
    {
        var row = ui.Stack(true);
        row.AddView(ui.Label(ui.L(label), 12), new LinearLayout.LayoutParams(0, -1, 1));
        var initial = style.Text(key, fallback);
        original[key] = initial;
        var value = draft.Text(key, initial);
        var sample = new View(ui.Activity);
        sample.Background = ui.Background(WorkbenchUi.FromCss(value, fallback), 5);
        var button = ui.Button(label, () => ui.Prompt(label, draft.Text(key, value), color =>
        {
            color = color.Trim();
            if (color.Length is not (7 or 9) || color[0] != '#' || color[1..].Any(character => !Uri.IsHexDigit(character)))
            {
                throw new FormatException("请输入有效的颜色。");
            }
            color = color.ToUpperInvariant();
            if (color.Length == 9 && color.EndsWith("FF", StringComparison.Ordinal))
            {
                color = color[..7];
            }
            draft[key] = color;
            sample.Background = ui.Background(WorkbenchUi.FromCss(color, fallback), 5);
            Changed?.Invoke();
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
        var initial = style.Text("position", "BOTTOM_CENTER");
        original["position"] = initial;
        var current = draft.Text("position", initial);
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
                    Changed?.Invoke();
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
