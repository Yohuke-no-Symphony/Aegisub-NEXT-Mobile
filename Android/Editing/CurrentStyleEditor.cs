using System.Text.Json.Nodes;
using System.Xml.Linq;
using Android.Text;
using Android.Views;
using Android.Widget;
using SkiaSharp;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class CurrentStyleEditor(WorkbenchUi ui, JsonObject cue, JsonObject draft, Action openLibrary, Action savePreset)
{
    private static readonly Lazy<string[]> fonts = new(ReadFonts);
    private TextView? applyButton;

    internal View Build(string presetName)
    {
        var styleFields = new SubtitleStyleFields(ui, cue["style"], draft);
        styleFields.Changed += UpdateApplyButton;
        var page = ui.Stack();
        var fields = ui.Stack();
        fields.SetPadding(ui.Unit(12), ui.Unit(10), ui.Unit(12), ui.Unit(12));
        var title = ui.Label(cue.Text("text"), 14, true);
        title.SetMaxLines(2);
        fields.AddView(title);
        fields.AddView(ui.Label(EditingTimestamp.From(cue["start"]).Display() + " – " + EditingTimestamp.From(cue["end"]).Display(), 11));
        styleFields.Section(fields, "字幕样式预设");
        var library = ui.Button(presetName, openLibrary);
        library.Id = Resource.Id.styles_open_library;
        library.ContentDescription = ui.L("样式库");
        library.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        library.Background = ui.Background(ui.Inset, 6);
        fields.AddView(library, -1, ui.Unit(36));

        styleFields.AddTo(fields);
        page.AddView(ui.Scroll(fields), WorkbenchUi.Grow());
        page.AddView(ui.Separator(), -1, ui.Unit(1));
        var footer = ui.Stack(true);
        footer.SetBackgroundColor(ui.Inset);
        footer.SetPadding(ui.Unit(8), ui.Unit(3), ui.Unit(8), ui.Unit(3));
        var save = ui.Button("存入样式库", () =>
        {
            Apply(styleFields);
            savePreset();
        });
        save.Id = Resource.Id.styles_save_preset;
        footer.AddView(save, new LinearLayout.LayoutParams(0, -1, 1));
        applyButton = ui.Button("应用当前样式", () => Apply(styleFields), true);
        applyButton.Id = Resource.Id.styles_apply_current;
        footer.AddView(applyButton, new LinearLayout.LayoutParams(0, -1, 1));
        page.AddView(footer, -1, ui.Unit(48));
        UpdateApplyButton();
        return page;
    }

    private void Apply(SubtitleStyleFields fields)
    {
        var patch = fields.CaptureChanges();
        if (patch.Count > 0)
        {
            ui.Command("applyStyle", new() { ["id"] = cue.Text("id"), ["style"] = patch });
            draft.Clear();
            UpdateApplyButton();
        }
    }

    internal static void PickFont(WorkbenchUi ui, string? current, Action<string> select, IEnumerable<string>? libraryFonts = null)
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
        var names = libraryFonts is null ? fonts.Value : fonts.Value.Concat(libraryFonts)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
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
