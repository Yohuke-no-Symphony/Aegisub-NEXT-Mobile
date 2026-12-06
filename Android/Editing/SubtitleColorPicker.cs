using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Globalization;

namespace AegiNext.Mobile.AndroidApp;

internal static class SubtitleColorPicker
{
    internal static void Show(WorkbenchUi ui, string title, string value, string fallback, Action<string> apply)
    {
        var color = WorkbenchUi.FromCss(value, fallback);
        var form = new WorkbenchForm(ui, title, close: "取消");
        var swatch = new View(ui.Activity);
        form.Rows.AddView(swatch, -1, ui.Unit(44));
        var rows = form.Section();
        int[] values = [color.R, color.G, color.B, color.A];
        var labels = new[] { "红色", "绿色", "蓝色", "不透明度" };
        for (var index = 0; index < values.Length; index++)
        {
            var channel = index;
            var row = ui.Stack();
            var heading = ui.Label(ChannelLabel(channel), 14);
            row.AddView(heading);
            var slider = new SeekBar(ui.Activity)
            {
                Max = 255,
                Progress = values[channel],
                ContentDescription = ui.L(labels[channel])
            };
            row.AddView(slider, -1, ui.Unit(36));
            slider.ProgressChanged += (_, eventArgs) =>
            {
                values[channel] = eventArgs.Progress;
                heading.Text = ChannelLabel(channel);
                UpdateSwatch();
            };
            form.AddRow(rows, row);
        }
        var save = ui.Button("应用", () =>
        {
            apply($"#{values[0]:X2}{values[1]:X2}{values[2]:X2}{values[3]:X2}");
            form.Dismiss();
        });
        form.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        UpdateSwatch();
        form.Show();

        string ChannelLabel(int index) => ui.L(labels[index]) + " " + values[index].ToString(CultureInfo.CurrentCulture);

        void UpdateSwatch()
        {
            swatch.Background = ui.Background(new Color(values[0], values[1], values[2], values[3]), 10, true);
            swatch.ContentDescription = $"#{values[0]:X2}{values[1]:X2}{values[2]:X2}{values[3]:X2}";
        }
    }
}
