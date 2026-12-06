using Android.Text;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TimingPostProcessorPanel(WorkbenchScreen screen)
{
    private const string PREFIX = "TimingPostProcessor.Options.";
    private WorkbenchUi Ui => screen.Ui;

    internal void Show(bool run, WorkbenchForm? parent = null)
    {
        var host = screen.Host;
        var project = host.State.Text("id");
        var cue = screen.Cue;
        var style = cue.Text("styleName");
        var withVideo = host.State.Flag("canExportVideo");
        var options = new JsonObject();
        var form = new WorkbenchForm(Ui, "事件后续处理器", close: run ? "取消" : "返回");
        TextView? execute = null;
        var saving = false;
        Action onChange = () => { };
        var valid = new Dictionary<string, bool>();
        var scopes = new List<(string Label, string? Value, bool Style)> { ("整个工程", null, false) };
        Spinner? scope = null;
        if (run)
        {
            if (style.Length > 0)
            {
                scopes.Add(("当前样式", style, true));
            }
            if (cue is not null)
            {
                scopes.Add(("当前字幕", cue.Text("id"), false));
            }
            scope = BurnInOptionsForm.AddPicker(Ui, form, form.Section("处理范围"), "处理范围", scopes.Select(item => item.Label).ToArray());
        }
        var details = form.Section("起止时间");
        var start = Switch(details, "LeadInEnabled", "提前入点");
        Number(details, "LeadInMilliseconds", "提前时间", 100, start);
        var end = Switch(details, "LeadOutEnabled", "延后出点");
        Number(details, "LeadOutMilliseconds", "延后时间", 350, end);
        var adjacency = form.Section("相邻字幕");
        var adjust = Switch(adjacency, "AdjacencyEnabled", "调整相邻字幕");
        Number(adjacency, "MaximumGapMilliseconds", "最大间隔", 300, adjust);
        Number(adjacency, "MaximumOverlapMilliseconds", "最大重叠", 50, adjust);
        Number(adjacency, "BiasPercent", "前条偏置", 90, adjust, 100, 1, "%");
        Switch? snap = null;
        if (!run || withVideo)
        {
            var video = form.Section("视频关键帧");
            snap = Switch(video, "KeyframeSnapEnabled", "吸附到视频关键帧");
            Number(video, "StartBeforeMilliseconds", "入点前", 200, snap);
            Number(video, "StartAfterMilliseconds", "入点后", 150, snap);
            Number(video, "EndBeforeMilliseconds", "出点前", 200, snap);
            Number(video, "EndAfterMilliseconds", "出点后", 250, snap);
        }
        if (!run)
        {
            form.Show(parent);
            return;
        }
        options["keyframeSnapEnabled"] = withVideo && snap?.Checked == true;
        var info = Ui.Label("");
        info.SetTextColor(WorkbenchDesign.Color("warning", Ui.Dark));
        form.Rows.AddView(info);
        CancellationTokenSource? cancellation = null;
        execute = Ui.Button("执行", Execute);
        form.Header.AddView(execute, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        void Update()
        {
            if (execute is not null)
            {
                execute.Enabled = !saving && valid.Values.All(value => value) &&
                    (start.Checked || end.Checked || adjust.Checked || snap?.Checked == true);
            }
        }
        onChange = Update;
        start.CheckedChange += (_, _) => Update();
        end.CheckedChange += (_, _) => Update();
        adjust.CheckedChange += (_, _) => Update();
        if (snap is not null)
        {
            snap.CheckedChange += (_, _) => Update();
        }
        form.Closed += () => cancellation?.Cancel();
        form.Rows.ViewAttachedToWindow += (_, _) => Update();
        Update();
        form.Show();

        async void Execute()
        {
            using var operation = new CancellationTokenSource();
            cancellation = operation;
            saving = true;
            Update();
            info.Text = "";
            var selected = scopes[Math.Max(0, scope!.SelectedItemPosition)];
            try
            {
                var command = new JsonObject
                {
                    ["kind"] = "applyTimingPostProcessor", ["parameters"] = options.DeepClone(),
                    ["id"] = selected.Style ? null : selected.Value, ["name"] = selected.Style ? selected.Value : null
                };
                if (snap?.Checked == true)
                {
                    info.Text = Ui.L("正在读取视频关键帧");
                    command["source"] = await host.ReadVideoTimingIndex(operation.Token);
                }
                operation.Token.ThrowIfCancellationRequested();
                if (host.State.Text("id") != project)
                {
                    throw new IOException("目标工程已切换。");
                }
                host.Execute(command);
                form.Dismiss();
            }
            catch (System.OperationCanceledException)
            {
            }
            catch (Exception failure)
            {
                info.Text = Ui.L(failure.GetBaseException().Message);
            }
            finally
            {
                cancellation = null;
                saving = false;
                Update();
            }
        }

        void Store(string key, JsonNode value)
        {
            options[char.ToLowerInvariant(key[0]) + key[1..]] = value.DeepClone();
            if (!run) { host.Perform("setSetting", new() { ["key"] = PREFIX + key, ["value"] = value }); }
        }

        Switch Switch(LinearLayout parent, string key, string label)
        {
            var enabled = host.Settings.At(PREFIX + key)?.GetValue<bool>() ?? true;
            options[char.ToLowerInvariant(key[0]) + key[1..]] = enabled;
            var control = new Switch(Ui.Activity) { Text = Ui.L(label), Checked = enabled };
            control.SetTextColor(Ui.Foreground);
            form.AddRow(parent, control);
            control.CheckedChange += (_, args) => Store(key, args.IsChecked);
            return control;
        }

        void Number(LinearLayout parent, string key, string label, int fallback, Switch related, int maximum = 5000, int step = 10, string suffix = " ms")
        {
            var item = Ui.Stack(true);
            item.SetGravity(GravityFlags.CenterVertical);
            var caption = Ui.Label(Ui.L(label));
            item.AddView(caption, new LinearLayout.LayoutParams(0, -2, 1));
            var value = (int)Math.Clamp(host.Settings.At(PREFIX).Number(key, fallback), 0, maximum);
            options[char.ToLowerInvariant(key[0]) + key[1..]] = value;
            if (run && suffix == " ms")
            {
                var input = new EditText(Ui.Activity)
                {
                    Text = value.ToString(CultureInfo.InvariantCulture), InputType = InputTypes.ClassNumber,
                    Gravity = GravityFlags.End | GravityFlags.CenterVertical, ContentDescription = Ui.L(label)
                };
                input.SetTextColor(Ui.Foreground);
                input.SetSingleLine();
                item.AddView(input, Ui.Unit(78), -2);
                item.AddView(Ui.Label(suffix));
                void Validate()
                {
                    var parsed = int.TryParse(input.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var time) && time <= maximum;
                    valid[key] = !related.Checked || parsed;
                    if (parsed)
                    {
                        Store(key, time);
                    }
                    item.Visibility = related.Checked ? ViewStates.Visible : ViewStates.Gone;
                    onChange();
                }
                input.TextChanged += (_, _) => Validate();
                related.CheckedChange += (_, _) => Validate();
                valid[key] = true;
            }
            else
            {
                var amount = Ui.Label(value.ToString(CultureInfo.CurrentCulture) + suffix);
                item.AddView(amount);
                void Adjust(int delta)
                {
                    value = Math.Clamp(value + delta, 0, maximum);
                    amount.Text = value.ToString(CultureInfo.CurrentCulture) + suffix;
                    Store(key, value);
                }
                item.AddView(Ui.Button("减少", () => Adjust(-step), symbol: "−"));
                item.AddView(Ui.Button("增加", () => Adjust(step), symbol: "+"));
                if (run)
                {
                    related.CheckedChange += (_, args) => item.Visibility = args.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                }
            }
            if (run && !related.Checked)
            {
                item.Visibility = ViewStates.Gone;
            }
            form.AddRow(parent, item);
        }
    }
}
