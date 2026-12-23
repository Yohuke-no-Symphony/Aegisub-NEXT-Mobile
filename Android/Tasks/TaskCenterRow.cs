using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TaskCenterRow
{
    private readonly WorkbenchUi ui;
    private readonly string id;
    private readonly bool video;
    private readonly TextView title;
    private readonly TextView badge;
    private readonly TextView time;
    private readonly TextView detail;
    private readonly TextView destructive;
    private readonly View share;
    private readonly View retry;
    private readonly View relink;
    private readonly LinearLayout actions;
    private readonly ProgressBar progress;
    private string state = "";

    internal TaskCenterRow(WorkbenchUi ui, string id, string kind)
    {
        this.ui = ui;
        this.id = id;
        video = kind == "video";
        var row = ui.Stack();
        row.SetBackgroundColor(WorkbenchDesign.Color("formCard", ui.Dark));
        row.SetPadding(ui.Unit(16), ui.Unit(10), ui.Unit(16), ui.Unit(8));
        var header = ui.Stack(true);
        header.SetGravity(GravityFlags.CenterVertical);
        var (symbol, label) = kind switch
        {
            "video" => ("preview", "视频压制"),
            "speakers" => ("waveform", "多人声"),
            "transcription" => ("subtitles", "转写"),
            "fill" => ("textSelection", "转写所选"),
            "koumori" => ("wand.and.stars", "Koumori 自动打轴"),
            _ => ("waveform", "音频分析")
        };
        header.AddView(ui.Icon(symbol, ui.Foreground, 17), ui.Unit(20), ui.Unit(22));
        header.AddView(ui.Label(ui.L(label), 16, true), new LinearLayout.LayoutParams(0, -2, 1));
        badge = ui.Label("", 12, true);
        badge.SetPadding(ui.Unit(8), ui.Unit(3), ui.Unit(8), ui.Unit(3));
        header.AddView(badge);
        row.AddView(header);
        var subtitle = ui.Stack(true);
        subtitle.SetGravity(GravityFlags.CenterVertical);
        title = ui.Label("", 14);
        title.SetSingleLine(true);
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        subtitle.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        time = ui.Label("", 12);
        time.SetTextColor(ui.Secondary);
        subtitle.AddView(time);
        row.AddView(subtitle);
        progress = new ProgressBar(ui.Activity, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
        row.AddView(progress, -1, -2);
        detail = ui.Label("", 13);
        detail.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        row.AddView(detail, -1, -2);
        actions = ui.Stack(true);
        share = ui.Button("存储或分享", anchor => ui.Menu(anchor,
            [("分享", () => Perform("taskShare")), ("保存视频", () => Perform("taskSave"))]));
        retry = ui.Button("重试", () => Perform("taskRetry"));
        relink = ui.Button("重新选择原素材", () => Perform("taskRelink"));
        actions.AddView(share);
        actions.AddView(retry);
        actions.AddView(relink);
        row.AddView(actions);
        destructive = ui.Button("取消", () => Perform(VideoJobStore.IsActive(state) ? "taskCancel" : "taskDelete"));
        destructive.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        var separator = new View(ui.Activity);
        separator.SetBackgroundColor(WorkbenchDesign.Color("formSeparator", ui.Dark));
        var container = ui.Stack();
        container.AddView(new WorkbenchSwipeRow(ui, row, destructive), -1, -2);
        container.AddView(separator, new LinearLayout.LayoutParams(-1, 1) { LeftMargin = ui.Unit(16), RightMargin = ui.Unit(16) });
        View = container;
    }

    internal View View { get; }

    internal void Update(JsonObject task, bool authorizing)
    {
        var next = task.Text("state");
        var active = VideoJobStore.IsActive(next);
        var checking = task.Flag("checkingMedia");
        if (next != state)
        {
            state = next;
            var (label, light, dark) = state switch
            {
                "preparing" => ("准备中", "#117785", "#63CADD"),
                "queued" => ("排队中", "#4545A7", "#A7A6FF"),
                "running" => ("运行中", "#145FAE", "#72B5FF"),
                "cancelling" => ("正在取消", "#995000", "#FFAD57"),
                "completed" => ("已完成", "#23753A", "#78D997"),
                "failed" => ("失败", "#AC2828", "#FF827E"),
                "cancelled" => ("已取消", "#5C626C", "#B3B9C5"),
                "interrupted" => ("已中断", "#805734", "#D6AB81"),
                "needsMedia" => ("需要媒体", "#763AA6", "#CD9FFB"),
                _ => (state, "#5C626C", "#B3B9C5")
            };
            var color = Color.ParseColor(ui.Dark ? dark : light);
            badge.Text = ui.L(label);
            badge.SetTextColor(color);
            badge.Background = ui.Background(WorkbenchUi.WithOpacity(color, .25f), 14);
            destructive.Text = ui.L(active ? "取消" : "删除");
            destructive.ContentDescription = destructive.Text;
        }
        SetText(title, task.Text("title"));
        SetText(time, (long?)task["started"] is > 0 and var started ? DateTimeOffset.FromUnixTimeSeconds(started).LocalDateTime.ToString("t") : "");
        var details = new List<string>();
        if (task.Text("message") is { Length: > 0 } message)
        {
            details.Add(ui.L(message));
        }
        if (task.Text("timingDevice") is { Length: > 0 } timing)
        {
            details.Add("Koumori · " + timing);
        }
        if (task.Text("requestedBackend") is { Length: > 0 } requested)
        {
            details.Add(ui.L("请求设备") + " " + requested);
        }
        if (task.Text("backend") is { Length: > 0 } backend)
        {
            details.Add(ui.L("执行设备") + " " + backend);
        }
        if (task.Text("fallbackReason") is { Length: > 0 } reason)
        {
            details.Add(ui.L(reason));
        }
        SetText(detail, string.Join("\n", details));
        SetVisible(detail, !string.IsNullOrEmpty(detail.Text));
        SetVisible(progress, active || checking);
        progress.Indeterminate = state == "preparing" || checking;
        progress.Progress = (int)Math.Clamp(task.Number("progress") * 1000, 0, 1000);
        var canShare = video && task.Flag("outputAvailable");
        var canRetry = task.Flag("retryable", video) && state is ("interrupted" or "cancelled" or "failed");
        var needsMedia = video && state == "needsMedia";
        SetVisible(share, canShare);
        SetVisible(retry, canRetry);
        SetVisible(relink, needsMedia);
        SetVisible(actions, canShare || canRetry || needsMedia);
        relink.Enabled = !authorizing;
        destructive.Enabled = state != "cancelling" && !checking;
    }

    private static void SetText(TextView view, string value)
    {
        if (view.Text != value)
        {
            view.Text = value;
        }
    }

    private static void SetVisible(View view, bool visible) => view.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;

    private void Perform(string action) => ui.Host.Perform(action, new() { ["id"] = id });
}
