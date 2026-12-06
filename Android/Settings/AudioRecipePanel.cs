using Android.App;
using Android.Content;
using Android.Text;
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
    private readonly JsonObject initial = ui.Host.Settings.At("AudioAnalysis.Recipe")?.DeepClone() as JsonObject ?? new();
    private AlertDialog? dialog;
    private int currentRate;

    internal void Show()
    {
        var body = ui.Stack();
        body.SetPadding(ui.Unit(12), ui.Unit(5), ui.Unit(12), ui.Unit(5));
        foreach (var option in options)
        {
            body.AddView(ui.Label(ui.L(option.Label)));
            var spinner = new Spinner(ui.Activity) { ContentDescription = ui.L(option.Label) };
            var labels = option.Key == "Window" ? ["Hann", "Hamming", "Blackman"] :
                option.Choices.Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
            spinner.Adapter = new ArrayAdapter<string>(ui.Activity, Android.Resource.Layout.SimpleSpinnerDropDownItem, labels);
            var index = Array.IndexOf(option.Choices, (int)initial.Number(option.Key, option.Default));
            spinner.SetSelection(index >= 0 ? index : Array.IndexOf(option.Choices, option.Default));
            selectors[option.Key] = spinner;
            body.AddView(spinner);
        }
        foreach (var limit in limits)
        {
            body.AddView(ui.Label(ui.L(limit.Label)));
            var input = new EditText(ui.Activity)
            {
                ContentDescription = ui.L(limit.Label),
                InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
                Text = initial.Number(limit.Key, limit.Default).ToString(CultureInfo.InvariantCulture)
            };
            input.SetSingleLine(true);
            fields[limit.Key] = input;
            input.TextChanged += (_, _) => Update();
            body.AddView(input);
        }
        currentRate = Rate();
        foreach (var selector in selectors.Values)
        {
            selector.ItemSelected += (_, _) => Update();
        }
        body.AddView(ui.Button("恢复默认", Reset));
        dialog = new AlertDialog.Builder(ui.Activity).SetTitle(ui.L("分析参数"))!.SetView(ui.Scroll(body))!
            .SetNegativeButton(ui.L("取消"), (_, _) => { })!.SetPositiveButton(ui.L("应用"), (_, _) => { })!.Show();
        dialog!.GetButton((int)DialogButtonType.Positive)!.Click += (_, _) => ui.Run(() =>
        {
            if (Read() is { } recipe)
            {
                ui.Host.Perform("setSetting", new() { ["key"] = "AudioAnalysis.Recipe", ["value"] = recipe });
                dialog.Dismiss();
            }
        });
        Update();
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
        if (dialog == null)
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
        dialog.GetButton((int)DialogButtonType.Positive)!.Enabled = changed;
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
