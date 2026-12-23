using Android.Content;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class SettingsPanel
{
    internal void ShowSpeech() => Show("语音分析");

    private static string ModelTitle(string kind) => kind switch
    {
        "segmentation" => "说话人分段",
        "embedding" => "声纹识别",
        "extraction" => "目标人声提取",
        _ => "Whisper 转写"
    };

    private void Speech(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "语音分析", close: "返回");
        var preferences = Ui.Activity.GetSharedPreferences("speech", FileCreationMode.Private)!;
        var qnn = AndroidKoumoriRuntime.CreateOptions(Ui.Activity).QnnProviderLibraryPath != null;
        var models = new JsonObject();
        var installed = false;
        var closed = false;
        CancellationTokenSource? operation = null;
        WorkbenchForm? manager = null;
        form.Closed += () =>
        {
            closed = true;
            operation?.Cancel();
        };
        Draw();
        form.Show(parent);
        _ = Run("list");

        async Task Run(string action, string? kind = null, string? id = null, bool folder = false)
        {
            if (operation != null || closed)
            {
                return;
            }
            using var source = new CancellationTokenSource();
            operation = source;
            var progress = new ProgressBar(Ui.Activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max = 1000, Indeterminate = true
            };
            if (action != "list")
            {
                var current = manager ?? form;
                current.Rows.RemoveAllViews();
                var status = current.Section();
                current.AddRow(status, progress);
                Add(current, status, "取消", () => operation?.Cancel());
            }
            try
            {
                models = await Host.SpeechModels(new()
                {
                    ["action"] = action, ["kind"] = kind, ["id"] = id, ["folder"] = folder
                }, new Progress<double>(value =>
                {
                    if (operation == source)
                    {
                        progress.Indeterminate = false;
                        progress.Progress = (int)(Math.Clamp(value, 0, 1) * progress.Max);
                    }
                }), source.Token);
                if (kind == "koumori")
                {
                    preferences.Edit()!.PutBoolean("imported", true)!.Apply();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Ui.Error(error.GetBaseException().Message);
                }
            }
            finally
            {
                operation = null;
                if (!closed)
                {
                    Draw();
                    if (manager != null)
                    {
                        DrawModels(manager);
                    }
                }
            }
        }

        void Device(LinearLayout section, string title, string key)
        {
            var npu = key == "koumori" && qnn;
            var value = preferences.GetString(key, "auto");
            (string Name, string Key, bool Supported)[] options =
                [("默认", "auto", true), ("NPU", "qnn", npu), ("GPU", "gpu", false), ("CPU", "cpu", true)];
            var row = Ui.Button(Ui.L(title) + "   " + Ui.L(options.FirstOrDefault(item => item.Key == value).Name ?? "默认"),
                anchor => Ui.Menu(anchor, options.Select(option => new WorkbenchMenuItem(Ui.L(option.Name),
                    option.Supported ? () =>
                    {
                        preferences.Edit()!.PutString(key, option.Key)!.Apply();
                        Draw();
                    } : null, value == option.Key))));
            form.AddRow(section, Ui.Identify(row, "speech_device_" + key));
            var reason = key == "koumori"
                ? (npu ? "NNAPI 无法保证使用 GPU。" : "没有可用的 QNN HTP，NNAPI 无法保证使用 GPU。")
                : key == "whisper" ? "当前 Android Whisper 运行库仅支持 CPU。" : "当前说话人运行库仅支持 CPU。";
            form.AddRow(section, Ui.Label(Ui.L(reason), 13));
        }

        void Draw()
        {
            form.Rows.RemoveAllViews();
            var timing = form.Section("自动打轴");
            var enabled = new Switch(Ui.Activity)
            {
                Text = Ui.L("启用 Koumori"), Checked = Host.Settings["Koumori"].Flag("Enabled", true)
            };
            enabled.CheckedChange += (_, args) => Set("Koumori.Enabled", args.IsChecked);
            form.AddRow(timing, enabled);
            Device(timing, "计算设备", "koumori");
            var imported = preferences.GetBoolean("imported", false);
            var available = File.Exists(Path.Combine(Ui.Activity.FilesDir!.AbsolutePath, "models", "koumori", "active"));
            void SelectSource(bool useImported)
            {
                preferences.Edit()!.PutBoolean("imported", useImported)!.Apply();
                Draw();
            }
            form.AddRow(timing, Ui.Button(Ui.L("模型来源") + "   " + Ui.L(imported ? "导入的模型" : "随包模型"),
                anchor => Ui.Menu(anchor, new WorkbenchMenuItem[]
                {
                    new(Ui.L("随包模型"), () => SelectSource(false), !imported),
                    new(Ui.L("导入的模型"), available ? () => SelectSource(true) : null, imported)
                })));
            Add(form, timing, "导入 Koumori 模型目录", () => _ = Run("import", "koumori"));
            AddStepper(form, timing, "智能吸附最大距离", "Koumori.MaximumSnapMilliseconds", 250, 1, 1000, 1);
            var section = form.Section("语音模型");
            form.AddRow(section, Ui.Identify(form.LabeledAction("管理模型", () =>
            {
                manager = new WorkbenchForm(Ui, "管理模型", close: "返回");
                manager.Closed += () =>
                {
                    manager = null;
                    operation?.Cancel();
                };
                DrawModels(manager);
                manager.Show(form);
            }, "chevronForward", navigation: true), "speech_models"));
            foreach (var kind in new[] { "whisper", "segmentation", "embedding", "extraction" })
            {
                var choices = models.Rows("models").Where(model => model.Text("kind") == kind && model.Flag("installed")).ToArray();
                var selected = choices.FirstOrDefault(model => model.Flag("selected"));
                var picker = Ui.Button(Ui.L(ModelTitle(kind)) + "   " + (selected?.Text("name") ?? Ui.L("未选用")),
                    anchor => Ui.Menu(anchor, choices.Select(model => new WorkbenchMenuItem(model.Text("name"),
                        () => _ = Run("activate", kind, model.Text("id")), model == selected))));
                picker.Enabled = choices.Length != 0;
                form.AddRow(section, picker);
            }
            Device(section, "Whisper 计算设备", "whisper");
            Device(section, "说话人计算设备", "speakers");
        }

        void DrawModels(WorkbenchForm page)
        {
            page.Rows.RemoveAllViews();
            var tabs = Ui.Stack(true);
            foreach (var showInstalled in new[] { false, true })
            {
                tabs.AddView(Ui.Button(showInstalled ? "已安装" : "可安装", () =>
                {
                    installed = showInstalled;
                    DrawModels(page);
                }, installed), WorkbenchUi.Grow(true));
            }
            page.Rows.AddView(tabs);
            var imports = page.Section();
            Add(page, imports, "导入 Whisper 模型", () => _ = Run("import", "whisper"));
            Add(page, imports, "导入 Whisper 模型目录", () => _ = Run("import", "whisper", folder: true));
            foreach (var group in models.Rows("models").Where(row => row.Flag("installed") == installed).GroupBy(row => row.Text("kind")))
            {
                var section = page.Section(ModelTitle(group.Key));
                foreach (var model in group)
                {
                    var name = model.Text("name");
                    var id = model.Text("id");
                    var item = Ui.Stack();
                    item.AddView(Ui.Label(name + "   " + Android.Text.Format.Formatter.FormatFileSize(Ui.Activity, (long)model.Number("bytes")), 16, true));
                    if (model.Text("source") is { Length: > 0 } url)
                    {
                        var link = Ui.Label(url, 12);
                        link.SetTextIsSelectable(true);
                        item.AddView(link);
                    }
                    var actions = Ui.Stack(true);
                    if (installed)
                    {
                        actions.AddView(model.Flag("selected") ? Ui.Label(Ui.L("已选用"))
                            : Ui.Button("选用", () => _ = Run("activate", group.Key, id)));
                        actions.AddView(Ui.Button("卸载", () => Ui.Confirm(Ui.L("卸载模型") + " " + name,
                            () => _ = Run("remove", group.Key, id))));
                    }
                    else
                    {
                        actions.AddView(Ui.Button("下载", () => _ = Run("download", group.Key, id)));
                        actions.AddView(Ui.Button("本地导入", () => _ = Run("import", group.Key, id)));
                    }
                    item.AddView(actions);
                    page.AddRow(section, item);
                }
            }
        }
    }
}
