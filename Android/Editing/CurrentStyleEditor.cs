using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using SkiaSharp;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class CurrentStyleEditor(WorkbenchUi ui, JsonObject cue, JsonObject draft, Action openLibrary, Action savePreset)
{
    private static readonly Lazy<string[]> fonts = new(ReadFonts);
    private readonly Dictionary<string, (double Lower, double Upper)> limits = [];
    private JsonNode? Style => cue["style"];
    private TextView? applyButton;

    internal View Build(string presetName)
    {
        var page = ui.Stack();
        var fields = ui.Stack();
        fields.SetPadding(ui.Unit(12), ui.Unit(10), ui.Unit(12), ui.Unit(12));
        var title = ui.Label(cue.Text("text"), 14, true);
        title.SetMaxLines(2);
        fields.AddView(title);
        fields.AddView(ui.Label(EditingTimestamp.From(cue["start"]).Display() + " – " + EditingTimestamp.From(cue["end"]).Display(), 11));
        Section(fields, "字幕样式预设");
        var library = ui.Button(presetName, openLibrary);
        library.Id = Resource.Id.styles_open_library;
        library.ContentDescription = ui.L("样式库");
        library.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        library.Background = ui.Background(ui.Inset, 6);
        fields.AddView(library, -1, ui.Unit(36));

        Section(fields, "字体");
        var family = ui.Stack(true);
        var font = TextField("字体", "fontFamily", "sans-serif");
        family.AddView(font, new LinearLayout.LayoutParams(0, -2, 1));
        family.AddView(ui.Button("搜索字体", () => PickFont(ui, font.Text, name => font.Text = name), symbol: "⌕"));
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
        page.AddView(ui.Scroll(fields), WorkbenchUi.Grow());
        page.AddView(ui.Separator(), -1, ui.Unit(1));
        var footer = ui.Stack(true);
        footer.SetBackgroundColor(ui.Inset);
        footer.SetPadding(ui.Unit(8), ui.Unit(3), ui.Unit(8), ui.Unit(3));
        var save = ui.Button("存入样式库", () =>
        {
            Apply();
            savePreset();
        });
        save.Id = Resource.Id.styles_save_preset;
        footer.AddView(save, new LinearLayout.LayoutParams(0, -1, 1));
        applyButton = ui.Button("应用当前样式", Apply, true);
        applyButton.Id = Resource.Id.styles_apply_current;
        footer.AddView(applyButton, new LinearLayout.LayoutParams(0, -1, 1));
        page.AddView(footer, -1, ui.Unit(48));
        UpdateApplyButton();
        return page;
    }

    private void Apply()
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
            patch["shadowX"] ??= Style.Number("shadowX", 2);
            patch["shadowY"] ??= Style.Number("shadowY", 2);
        }
        if (patch.Count > 0)
        {
            ui.Command("applyStyle", new() { ["id"] = cue.Text("id"), ["style"] = patch });
            draft.Clear();
            UpdateApplyButton();
        }
    }

    private void Section(LinearLayout target, string label)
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
            Text = draft.Text(key, Style.Text(key, fallback)),
            TextSize = 14,
            ContentDescription = ui.L(label),
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions
        };
        field.SetTextColor(ui.Foreground);
        field.SetSingleLine(true);
        field.TextChanged += (_, _) =>
        {
            draft[key] = field.Text?.Trim() ?? "";
            UpdateApplyButton();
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
        button.Checked = draft.Flag(key, Style.Flag(key));
        button.SetTextColor(ui.Foreground);
        button.CheckedChange += (_, e) =>
        {
            draft[key] = e.IsChecked;
            UpdateApplyButton();
        };
        parent.AddView(button, ui.Unit(42), ui.Unit(36));
    }

    private void ColorField(LinearLayout parent, string label, string key, string fallback)
    {
        var row = ui.Stack(true);
        row.AddView(ui.Label(ui.L(label), 12), new LinearLayout.LayoutParams(0, -1, 1));
        var value = draft.Text(key, Style.Text(key, fallback));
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
            UpdateApplyButton();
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
        var current = draft.Text("position", Style.Text("position", "BOTTOM_CENTER"));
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
                    UpdateApplyButton();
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

    internal static void PickFont(WorkbenchUi ui, string? current, Action<string> select)
    {
        var form = new WorkbenchForm(ui, "字体", "subtitle_fonts", close: "取消", scroll: false);
        var filter = new EditText(ui.Activity)
        {
            Id = Resource.Id.subtitle_fonts_search,
            Hint = ui.L("搜索字体"),
            TextSize = 14,
            ContentDescription = ui.L("搜索字体")
        };
        filter.SetSingleLine(true);
        form.Rows.AddView(filter);
        var list = new ListView(ui.Activity) { ChoiceMode = ChoiceMode.Single };
        form.Rows.AddView(list, WorkbenchUi.Grow());
        var names = fonts.Value;
        if (!string.IsNullOrWhiteSpace(current) && !names.Contains(current, StringComparer.CurrentCultureIgnoreCase))
        {
            names = names.Append(current).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        string[] matches = [];
        void Update()
        {
            var text = filter.Text?.Trim() ?? "";
            matches = names.Where(font => font.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            list.ClearChoices();
            list.Adapter = new ArrayAdapter<string>(ui.Activity, Android.Resource.Layout.SimpleListItemSingleChoice, matches);
            var active = Array.FindIndex(matches, font => string.Equals(font, current, StringComparison.CurrentCultureIgnoreCase));
            if (active >= 0)
            {
                list.SetItemChecked(active, true);
            }
        }
        filter.TextChanged += (_, _) => Update();
        list.ItemClick += (_, e) => ui.Run(() =>
        {
            select(matches[e.Position]);
            form.Dismiss();
        });
        Update();
        form.Show();
    }

    private static string[] ReadFonts()
    {
        var names = new HashSet<string>(["sans-serif", "serif", "monospace"], StringComparer.OrdinalIgnoreCase);
        names.UnionWith(SKFontManager.Default.FontFamilies);
        try
        {
            foreach (var item in XDocument.Load("/system/etc/fonts.xml").Descendants("family"))
            {
                if (item.Attribute("name")?.Value is { Length: > 0 } family)
                {
                    names.Add(family);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
        }
        return names.Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private void UpdateApplyButton()
    {
        if (applyButton != null)
        {
            applyButton.Enabled = draft.Count > 0;
            applyButton.Alpha = applyButton.Enabled ? 1 : .45f;
        }
    }
}
