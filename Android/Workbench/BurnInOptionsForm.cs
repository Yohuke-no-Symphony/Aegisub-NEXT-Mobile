using Android.Text;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class BurnInOptionsForm
{
    private static readonly int?[] DefaultHeights = [null, 1080, 720, 480];
    private static readonly string[] Qualities = ["small", "balanced", "high"];
    private readonly Spinner height;
    private readonly WorkbenchUi ui;
    private readonly Spinner encoder;
    private readonly Spinner quality;
    private readonly View qualityRow;
    private readonly EditText bitrate;
    private readonly TextView warning;
    private JsonObject retained = new();
    private int?[] heights = DefaultHeights;
    internal event Action? Changed;

    internal BurnInOptionsForm(WorkbenchUi ui, WorkbenchForm form, LinearLayout section)
    {
        this.ui = ui;
        height = AddPicker(ui, form, section, "分辨率", ["跟随素材", "1080p", "720p", "480p"]);
        encoder = AddPicker(ui, form, section, "编码方式", ["自动编码", "硬件编码"]);
        var bitrateLabel = ui.L("目标视频码率（Mbps）");
        var bitrateRow = form.FieldRow();
        bitrateRow.AddView(form.FieldLabel(bitrateLabel), WorkbenchUi.Grow(true));
        bitrate = new EditText(ui.Activity)
        {
            Hint = ui.L("自动"),
            TextSize = form.TextSize,
            InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal,
            ContentDescription = bitrateLabel,
            Gravity = GravityFlags.End | GravityFlags.CenterVertical
        };
        bitrate.SetSingleLine(true);
        bitrate.SetTextColor(form.Foreground);
        bitrateRow.AddView(bitrate, new LinearLayout.LayoutParams(ui.Unit(112), -2) { MarginStart = ui.Unit(12) });
        form.AddRow(section, bitrateRow);
        quality = AddPicker(ui, form, section, "质量", ["小文件", "均衡", "高质量"]);
        qualityRow = (View)quality.Parent!;
        warning = form.FieldLabel(ui.L("视频码率须在 0.1 到 200 Mbps 之间。"));
        warning.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        warning.SetPaddingRelative(form.HorizontalInset, ui.Unit(8), form.HorizontalInset, ui.Unit(8));
        section.AddView(warning, -1, -2);
        Load(null);
        bitrate.TextChanged += (_, _) => Update();
        height.ItemSelected += (_, _) => Update();
        encoder.ItemSelected += (_, _) => Update();
        quality.ItemSelected += (_, _) => Update();
    }

    internal void Load(JsonObject? settings)
    {
        retained = settings?.DeepClone().AsObject() ?? new();
        var outputHeight = (int?)retained["height"];
        var requested = outputHeight is > 0 && !DefaultHeights.Contains(outputHeight) ? [.. DefaultHeights, outputHeight] : DefaultHeights;
        if (!heights.SequenceEqual(requested))
        {
            heights = requested;
            SetOptions(ui, height, heights.Select(value => value is { } size ? $"{size}p" : "跟随素材").ToArray());
        }
        height.SetSelection(Math.Max(0, Array.IndexOf(heights, outputHeight)));
        encoder.SetSelection(retained.Text("encoder") == "hardware" ? 1 : 0);
        var selectedQuality = Array.IndexOf(Qualities, retained.Text("quality", "balanced"));
        quality.SetSelection(selectedQuality < 0 ? 1 : selectedQuality);
        bitrate.Text = (int?)retained["videoBitrate"] is { } bits
            ? (bits / 1_000_000m).ToString("0.######", CultureInfo.InvariantCulture) : "";
        Update();
    }

    internal JsonObject? Read()
    {
        var text = (bitrate.Text ?? "").Trim().Replace(',', '.');
        int? bits = null;
        if (text.Length != 0)
        {
            if (!Regex.IsMatch(text, @"\A(?:[0-9]+(?:\.[0-9]{0,6})?|\.[0-9]{1,6})\z") ||
                !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) || rate is < .1m or > 200m)
            {
                return null;
            }
            bits = (int)(rate * 1_000_000);
        }
        var options = retained.DeepClone().AsObject();
        options["height"] = heights[Math.Clamp(height.SelectedItemPosition, 0, heights.Length - 1)];
        options["encoder"] = encoder.SelectedItemPosition == 1 ? "hardware" : "automatic";
        options["quality"] = Qualities[Math.Max(0, quality.SelectedItemPosition)];
        options["videoBitrate"] = bits;
        return options;
    }

    private void Update()
    {
        var options = Read();
        warning.Visibility = options is null ? ViewStates.Visible : ViewStates.Gone;
        qualityRow.Visibility = options is not null && options["videoBitrate"] is null ? ViewStates.Visible : ViewStates.Gone;
        Changed?.Invoke();
    }

    internal static Spinner AddPicker(WorkbenchUi ui, WorkbenchForm form, LinearLayout parent, string label, IReadOnlyList<string> options)
    {
        var row = form.FieldRow();
        var title = form.FieldLabel(ui.L(label));
        row.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        var picker = new Spinner(ui.Activity) { ContentDescription = ui.L(label) };
        SetOptions(ui, picker, options);
        picker.Background = null;
        picker.SetPadding(0, 0, 0, 0);
        row.AddView(picker, -2, -2);
        row.AddView(ui.Icon("picker", ui.Accent, 14), new LinearLayout.LayoutParams(ui.Unit(16), ui.Unit(18)) { LeftMargin = ui.Unit(4) });
        row.Click += (_, _) => picker.PerformClick();
        form.AddRow(parent, row);
        return picker;
    }

    private static void SetOptions(WorkbenchUi ui, Spinner picker, IReadOnlyList<string> options)
    {
        var adapter = new FormChoiceAdapter(ui, options.Select(ui.L).ToArray());
        adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        picker.Adapter = adapter;
    }
}
