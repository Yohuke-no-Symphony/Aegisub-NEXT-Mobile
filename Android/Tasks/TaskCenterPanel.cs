using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TaskCenterPanel(WorkbenchUi ui)
{
    private IWorkbenchHost Host => ui.Host;

    internal void Show()
    {
        var form = new WorkbenchForm(ui, "任务中心", "tasks");
        void Update()
        {
            form.Rows.RemoveAllViews();
            var entries = Host.Tasks.OfType<JsonObject>().OrderByDescending(row => row.Number("started")).ToArray();
            form.UsePlainBackground(entries.Length == 0);
            form.Rows.SetGravity(entries.Length == 0 ? GravityFlags.Center : GravityFlags.Top);
            if (entries.Length == 0)
            {
                var symbol = ui.Icon("tasks", form.Label, 53);
                form.Rows.AddView(symbol, ui.Unit(58), ui.Unit(48));
                var empty = ui.Label(ui.L("暂无任务"), 22, true);
                empty.SetTextColor(form.Foreground);
                empty.Gravity = GravityFlags.Center;
                form.Rows.AddView(empty, new LinearLayout.LayoutParams(-1, -2) { TopMargin = ui.Unit(16) });
                return;
            }
            var section = form.Section();
            foreach (var task in entries)
            {
                form.AddRow(section, Row(task));
            }
        }
        form.Closed += () => Host.Changed -= Update;
        Host.Changed += Update;
        Update();
        form.Show();
    }

    private View Row(JsonObject task)
    {
        var id = task.Text("id");
        var state = task.Text("state");
        var video = task.Text("kind") == "video";
        var active = ExportPanel.IsActive(state);
        var row = ui.Stack();
        row.SetBackgroundColor(WorkbenchDesign.Color("formCard", ui.Dark));
        row.SetPadding(ui.Unit(10), ui.Unit(6), ui.Unit(10), ui.Unit(6));
        var header = ui.Stack(true);
        header.AddView(ui.Label(ui.L(video ? "视频压制" : "音频分析"), 16, true), new LinearLayout.LayoutParams(0, -2, 1));
        var badge = ui.Label(ui.L(StateLabel(state)), 12, true);
        var warning = state is "failed" or "needsMedia" or "interrupted";
        var badgeColor = warning ? WorkbenchDesign.Color("warning", ui.Dark) : ui.Accent;
        badge.SetTextColor(badgeColor);
        badge.Background = ui.Background(WorkbenchUi.WithOpacity(badgeColor, .15f), 14);
        header.AddView(badge);
        row.AddView(header);
        var subtitle = ui.Stack(true);
        var title = ui.Label(task.Text("title"), 14);
        title.SetSingleLine(true);
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        subtitle.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        if ((long?)task["started"] is > 0 and var started)
        {
            var time = ui.Label(DateTimeOffset.FromUnixTimeSeconds(started).LocalDateTime.ToString("t"), 12);
            time.SetTextColor(ui.Secondary);
            subtitle.AddView(time);
        }
        row.AddView(subtitle);
        if (active)
        {
            row.AddView(new ProgressBar(ui.Activity, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max = 1000, Progress = (int)Math.Clamp(task.Number("progress") * 1000, 0, 1000), Indeterminate = state == "preparing"
            });
        }
        if (task.Text("message") is { Length: > 0 } message)
        {
            var detail = ui.Label(message, 13);
            detail.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
            row.AddView(detail);
        }
        var actions = ui.Stack(true);
        void Add(string label, string action) => actions.AddView(ui.Button(label, () => Host.Perform(action, new() { ["id"] = id })));
        if (video && state == "completed")
        {
            Add("存储或分享", "taskShare");
            Add("保存视频", "taskSave");
        }
        if (video && task.Flag("retryable", true) && state is "interrupted" or "cancelled" or "failed")
        {
            Add("重试", "taskRetry");
        }
        if (video && state == "needsMedia")
        {
            Add("重新选择原素材", "taskRelink");
        }
        row.AddView(actions);
        var destructive = ui.Button(active ? "取消" : "删除", () => Host.Perform(active ? "taskCancel" : "taskDelete", new() { ["id"] = id }));
        destructive.Enabled = state != "cancelling";
        destructive.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        return new WorkbenchSwipeRow(ui, row, destructive);
    }

    private static string StateLabel(string state) => state switch
    {
        "queued" => "排队中",
        "preparing" => "准备中",
        "running" => "运行中",
        "cancelling" => "正在取消",
        "completed" => "已完成",
        "cancelled" => "已取消",
        "interrupted" => "已中断",
        "needsMedia" => "需要媒体",
        "failed" => "失败",
        _ => state
    };
}
