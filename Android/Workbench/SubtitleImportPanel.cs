using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleImportPanel(WorkbenchUi ui)
{
    internal Task Show(string name, JsonObject report, Action commit)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var form = new WorkbenchForm(ui, "确认导入字幕", "subtitle_import", "取消");
        var counts = form.Section();
        form.AddRow(counts, ui.Label(ui.L("来源") + "  " + name));
        form.AddRow(counts, ui.Label(ui.L("字幕") + "  " + report.Number("subtitleCount")));
        form.AddRow(counts, ui.Label(ui.L("图形") + "  " + report.Number("graphicCount")));
        var tracks = form.Section("新轨道");
        foreach (var track in report["tracks"]?.AsArray() ?? [])
        {
            form.AddRow(tracks, ui.Label(track?.ToString() ?? ""));
        }
        if (report.Rows("samples").ToArray() is { Length: > 0 } samples)
        {
            var example = form.Section("字幕预览");
            foreach (var sample in samples)
            {
                var cue = ui.Stack();
                var timing = ui.Label(WorkbenchData.Clock(sample["start"].Seconds()) + " – " + WorkbenchData.Clock(sample["end"].Seconds()), 12);
                timing.SetTextColor(ui.Secondary);
                cue.AddView(timing);
                cue.AddView(ui.Label(sample.Text("text")));
                form.AddRow(example, cue);
            }
        }
        if (report.Rows("diagnostics").ToArray() is { Length: > 0 } diagnostics)
        {
            var details = form.Section("转换诊断");
            foreach (var diagnostic in diagnostics)
            {
                form.AddRow(details, ui.Label(diagnostic.Text("message")));
            }
        }
        var errorLabel = ui.Label("");
        errorLabel.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        form.Rows.AddView(errorLabel);
        var button = ui.Identify(ui.Button("导入", () =>
        {
            try
            {
                commit();
                form.Dismiss();
            }
            catch (Exception failure)
            {
                errorLabel.Text = ui.L(failure.GetBaseException().Message);
            }
        }), "subtitle_import_commit");
        button.SetTextColor(ui.Accent);
        form.Header.AddView(button, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        form.Closed += () => completion.TrySetResult();
        form.Show();
        return completion.Task;
    }
}
