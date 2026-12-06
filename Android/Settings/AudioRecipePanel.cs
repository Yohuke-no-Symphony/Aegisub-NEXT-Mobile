using Android.Text;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class AudioRecipePanel(WorkbenchUi ui)
{
    private static readonly (string Key, string Label, int Default, int[] Choices)[] options =
    [
        ("WaveformBaseSamples", "采样窗口", 512, [128, 256, 512, 1024, 2048]),
        ("SpectrumSampleRate", "采样率", 16000, [8000, 16000, 24000, 48000]),
        ("FftSize", "FFT 大小", 1024, [512, 1024, 2048, 4096]),
        ("HopDivisor", "窗口重叠", 4, [2, 4, 8]),
        ("FrequencyBins", "频率分带", 128, [64, 128, 256, 512]),
        ("Window", "窗函数", 0, [0, 1, 2])
    ];

    private static readonly (string Key, string Label, double Default)[] limits =
    [
        ("MinimumFrequency", "最低频率（Hz）", 40),
        ("MaximumFrequency", "最高频率（Hz）", 8000),
        ("MinimumDecibels", "最低强度（dB）", -80),
        ("MaximumDecibels", "最高强度（dB）", 0)
    ];

    private readonly Dictionary<string, Spinner> selectors = new();
    private readonly Dictionary<string, EditText> fields = new();
    private JsonObject initial = ui.Host.Settings.At("AudioAnalysis.Recipe")?.DeepClone() as JsonObject ?? new();
    private TextView? apply;
    private int currentRate;

    internal void Show(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(ui, "分析参数", close: "返回");
        var waveform = form.Section("波形");
        var spectrum = form.Section("语谱");
        foreach (var option in options)
        {
            var labels = option.Key == "Window" ? ["Hann", "Hamming", "Blackman"] :
                option.Choices.Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
            var section = option.Key == "WaveformBaseSamples" ? waveform : spectrum;
            var spinner = BurnInOptionsForm.AddPicker(ui, form, section, option.Label, labels);
            var index = Array.IndexOf(option.Choices, (int)initial.Number(option.Key, option.Default));
            spinner.SetSelection(index >= 0 ? index : Array.IndexOf(option.Choices, option.Default));
            selectors[option.Key] = spinner;
        }
        foreach (var limit in limits)
        {
            var row = ui.Stack(true);
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(ui.Unit(13), 0, ui.Unit(13), 0);
            row.AddView(ui.Label(ui.L(limit.Label), 17), WorkbenchUi.Grow(true));
            var input = new EditText(ui.Activity)
            {
                ContentDescription = ui.L(limit.Label),
                Gravity = GravityFlags.End | GravityFlags.CenterVertical,
                InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
                Text = initial.Number(limit.Key, limit.Default).ToString(CultureInfo.InvariantCulture)
            };
            input.SetTextColor(form.Foreground);
            input.SetSingleLine(true);
            fields[limit.Key] = input;
            input.TextChanged += (_, _) => Update();
            row.AddView(input, ui.Unit(85), -2);
            form.AddRow(spectrum, row);
        }
        currentRate = Rate();
        foreach (var selector in selectors.Values)
        {
            selector.ItemSelected += (_, _) => Update();
        }
        form.AddRow(spectrum, form.ActionRow("恢复默认", Reset));
        apply = ui.Button("应用", () =>
        {
            if (Read() is { } recipe)
            {
                ui.Host.Perform("setSetting", new() { ["key"] = "AudioAnalysis.Recipe", ["value"] = recipe });
                initial = recipe;
                Update();
            }
        });
        form.Header.AddView(apply, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        Update();
        form.Show(parent);
    }

    private int Rate()
    {
        var sampleRate = options.First(option => option.Key == "SpectrumSampleRate");
        var index = selectors[sampleRate.Key].SelectedItemPosition;
        return index >= 0 && index < sampleRate.Choices.Length ? sampleRate.Choices[index] : sampleRate.Default;
    }

    private void Reset()
    {
        foreach (var option in options)
        {
            selectors[option.Key].SetSelection(Array.IndexOf(option.Choices, option.Default));
        }
        foreach (var limit in limits)
        {
            fields[limit.Key].Text = limit.Default.ToString(CultureInfo.InvariantCulture);
        }
        Update();
    }

    private void Update()
    {
        if (apply is null)
        {
            return;
        }
        var rate = Rate();
        if (currentRate != rate)
        {
            currentRate = rate;
            var maximum = fields["MaximumFrequency"];
            if (double.TryParse(maximum.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > rate / 2.0)
            {
                maximum.Text = (rate / 2).ToString(CultureInfo.InvariantCulture);
            }
        }
        var recipe = Read();
        var changed = recipe != null &&
            (options.Any(option => recipe.Number(option.Key) != initial.Number(option.Key, option.Default)) ||
             limits.Any(limit => recipe.Number(limit.Key) != initial.Number(limit.Key, limit.Default)));
        apply.Enabled = changed;
    }

    private JsonObject? Read()
    {
        var recipe = initial.DeepClone().AsObject();
        foreach (var option in options)
        {
            var index = selectors[option.Key].SelectedItemPosition;
            if (index < 0)
            {
                return null;
            }
            recipe[option.Key] = option.Choices[index];
        }
        foreach (var limit in limits)
        {
            if (!double.TryParse(fields[limit.Key].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            {
                return null;
            }
            recipe[limit.Key] = value;
        }
        var minHz = recipe.Number("MinimumFrequency");
        var maxHz = recipe.Number("MaximumFrequency");
        var minDb = recipe.Number("MinimumDecibels");
        var maxDb = recipe.Number("MaximumDecibels");
        return minHz >= 10 && minHz < maxHz && maxHz <= Rate() / 2.0 &&
            minDb is >= -160 and <= -10 && maxDb is >= -40 and <= 20 &&
            (maxDb - minDb) is >= 10 and <= 160 ? recipe : null;
    }
}
