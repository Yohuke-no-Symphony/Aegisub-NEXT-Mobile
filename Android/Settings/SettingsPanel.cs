using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SettingsPanel(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private WorkbenchForm? activeForm;
    internal string? VisiblePage => activeForm?.VisibleTitle;
    private static readonly (int Id, string Title, string Gesture)[] shortcuts =
    [
        (0,"新建工程","CmdOrCtrl+N"),(1,"打开工程","CmdOrCtrl+O"),(2,"保存工程","CmdOrCtrl+S"),(3,"另存为","CmdOrCtrl+Shift+S"),
        (4,"打开媒体","CmdOrCtrl+Shift+O"),(5,"导入字幕","CmdOrCtrl+I"),(6,"字幕导出","CmdOrCtrl+Shift+E"),(7,"撤销","CmdOrCtrl+Z"),
        (8,"重做","CmdOrCtrl+Shift+Z"),(9,"设置","CmdOrCtrl+OemComma"),(10,"播放／暂停","Space"),(11,"后退五秒",""),(12,"前进五秒",""),
        (15,"添加字幕","CmdOrCtrl+Enter"),(16,"删除字幕","Delete"),(17,"在播放头拆分字幕","CmdOrCtrl+Shift+D"),(18,"合并字幕","CmdOrCtrl+Shift+M"),
        (19,"视频压制","CmdOrCtrl+E"),(34,"字幕详情",""),(39,"复制片段","CmdOrCtrl+C"),(40,"粘贴片段","CmdOrCtrl+V"),
        (41,"试听入点前","Q"),(42,"试听出点后","W"),(43,"试听字幕开头","E"),(44,"试听当前字幕","R"),(48,"合并工程",""),
        (49,"定位到片段起点","Shift+Q"),(50,"定位到片段终点","Shift+W"),(64,"试听字幕结尾",""),(65,"上一帧","Left"),(66,"下一帧","Right")
    ];
    internal void Show() => Show(null);

    internal void Restore(string? page)
    {
        if (page is not null)
        {
            Show(page);
        }
    }

    internal void Close() => activeForm?.Dismiss();

    private void Show(string? restoredPage)
    {
        if (activeForm is not null)
        {
            return;
        }
        var form = new WorkbenchForm(Ui, "设置", "settings");
        activeForm = form;
        var sections = form.Section();
        (string Title, Action Open)[] pages =
        [
            ("快捷键", () => Shortcuts(form)),
            ("配色", () => Colors(form)),
            ("外观和语言", () => Appearance(form)),
            ("事件后续处理器", () => new TimingPostProcessorPanel(screen).Show(false, form)),
            ("音频分析", () => Audio(form)),
            ("预览", () => Preview(form)),
            ("压制预设", () => Presets(form))
        ];
        foreach (var page in pages)
        {
            var row = form.LabeledAction(page.Title, page.Open, "chevronForward", navigation: true);
            if (page.Title == "外观和语言")
            {
                Ui.Identify(row, "settings_appearance");
            }
            else if (page.Title == "音频分析")
            {
                Ui.Identify(row, "settings_audio_analysis");
            }
            form.AddRow(sections, row);
        }
        var transfer = form.Section("导入和导出");
        string? lastVersion = null;
        string? lastStatus = null;
        bool? lastBusy = null;
        void RefreshTransfer()
        {
            var busy = Host.State.Flag("settingsTransferring");
            var status = Host.State.Text("settingsTransferStatus", "正在处理设置…");
            var version = Host.Settings["importedVersion"]?.ToString();
            if (lastBusy == busy && lastVersion == version && lastStatus == status)
            {
                return;
            }
            lastBusy = busy;
            lastVersion = version;
            lastStatus = status;
            transfer.RemoveAllViews();
            AddTransfer("导入设置", "importSettings", "save");
            AddTransfer("导出设置", "exportSettings", "export");
            if (version is not null)
            {
                var versionRow = Ui.Stack(true);
                versionRow.SetGravity(GravityFlags.CenterVertical);
                versionRow.SetPadding(Ui.Unit(13), 0, Ui.Unit(13), 0);
                versionRow.AddView(Ui.Label(Ui.L("桌面设置包版本"), 17), WorkbenchUi.Grow(true));
                versionRow.AddView(Ui.Label("v" + version, 17), -2, -2);
                form.AddRow(transfer, versionRow);
            }
            if (busy)
            {
                var progress = Ui.Stack(true);
                progress.SetPadding(Ui.Unit(20), 0, Ui.Unit(20), 0);
                progress.SetGravity(GravityFlags.CenterVertical);
                progress.AddView(new ProgressBar(Ui.Activity) { Indeterminate = true }, Ui.Unit(22), Ui.Unit(22));
                progress.AddView(Ui.Label(Ui.L(status)), -2, -2);
                form.AddRow(transfer, progress);
            }

            void AddTransfer(string title, string action, string icon)
            {
                var row = form.LabeledAction(title, () => Host.Perform(action), icon);
                row.Enabled = !busy;
                row.Alpha = busy ? 0.45f : 1;
                form.AddRow(transfer, row);
            }
        }
        Host.Changed += RefreshTransfer;
        form.Closed += () =>
        {
            Host.Changed -= RefreshTransfer;
            activeForm = null;
        };
        RefreshTransfer();
        form.Show();
        if (restoredPage is not null)
        {
            pages.FirstOrDefault(page => page.Title == restoredPage).Open?.Invoke();
        }
    }

    private void Set(string key, JsonNode value) => Host.Perform("setSetting", new() { ["key"] = key, ["value"] = value });

    private void Add(WorkbenchForm form, LinearLayout section, string label, Action action)
    {
        form.AddRow(section, form.ActionRow(label, action));
    }

    private Spinner Choice(WorkbenchForm form, LinearLayout section, string key, string title, string[] titles, JsonNode[] values, int fallback = 0)
    {
        var picker = BurnInOptionsForm.AddPicker(Ui, form, section, title, titles);
        var selected = Array.FindIndex(values, value => JsonNode.DeepEquals(value, Host.Settings.At(key)));
        if (selected < 0)
        {
            selected = fallback;
        }
        picker.SetSelection(selected);
        picker.ItemSelected += (_, args) =>
        {
            if (args.Position != selected)
            {
                selected = args.Position;
                Set(key, values[selected]);
            }
        };
        return picker;
    }

    private void Appearance(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "外观和语言", close: "返回");
        var rows = form.Section();
        Choice(form, rows, "Theme", "外观", ["跟随系统", "浅色", "深色"], [0, 1, 2]);
        var language = Host.Settings.Text("Language", "system");
        string[] labels = ["跟随系统", "简体中文", "English"];
        JsonNode[] values = ["system", "zh-CN", "en-US"];
        if (language is not ("system" or "zh-CN" or "en-US"))
        {
            labels = [.. labels, language];
            values = [.. values, JsonValue.Create(language)!];
        }
        Ui.Identify(Choice(form, rows, "Language", "语言", labels, values), "settings_appearance_language");
        var timeline = form.Section("时间线");
        var dragOffset = new Switch(Ui.Activity)
        {
            Text = Ui.L("显示拖动偏移提示"),
            Checked = Host.Settings.Flag("TimelineDragOffsetTooltipEnabled", true)
        };
        dragOffset.CheckedChange += (_, args) => Set("TimelineDragOffsetTooltipEnabled", args.IsChecked);
        form.AddRow(timeline, Ui.Identify(dragOffset, "settings_timeline_drag_offset"));
        form.Show(parent);
    }

    private void Colors(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "配色", close: "返回");
        var workbench = form.Section("工作台");
        var color = WorkbenchDesign.Color("defaultAccent", Ui.Dark);
        AddColor(workbench, "AccentColor", "强调色", $"#{color.R:X2}{color.G:X2}{color.B:X2}", false);
        var audio = form.Section("音频分析");
        AddColor(audio, "AudioGraph.Waveform", "波形", "#79D5DBB0");
        AddColor(audio, "AudioGraph.Low", "语谱低能量", "#121C16", false);
        AddColor(audio, "AudioGraph.Mid", "语谱中能量", "#2F53AC", false);
        AddColor(audio, "AudioGraph.High", "语谱高能量", "#FFF816", false);
        var timeline = form.Section("时间线");
        AddColor(timeline, "TimelineClips.SelectedClip", "选中的片段", "#4568DCB8");
        AddColor(timeline, "TimelineClips.InactiveClip", "未选中的片段", "#8490A033");
        AddColor(timeline, "TimelineClips.StartLine", "入点", "#75D4A4");
        AddColor(timeline, "TimelineClips.EndLine", "出点", "#EB8795");
        form.Show(parent);

        void AddColor(LinearLayout section, string key, string label, string fallback, bool alpha = true)
        {
            var row = Ui.Stack(true);
            row.SetGravity(GravityFlags.CenterVertical);
            var swatch = new View(Ui.Activity);
            void Update() => swatch.Background = Ui.Background(WorkbenchUi.FromCss(Host.Settings.At(key)?.ToString() ?? fallback, fallback), 12);
            Update();
            var picker = form.ActionRow(label, () => ColorPicker(key, label, fallback, alpha, Update));
            row.AddView(picker, new LinearLayout.LayoutParams(0, -2, 1));
            row.AddView(swatch, new LinearLayout.LayoutParams(Ui.Unit(24), Ui.Unit(24)) { RightMargin = Ui.Unit(12) });
            form.AddRow(section, row);
        }
    }

    private void ColorPicker(string key, string label, string fallback, bool alpha, Action changed)
    {
        var color = WorkbenchUi.FromCss(Host.Settings.At(key)?.ToString() ?? fallback, fallback);
        var form = new WorkbenchForm(Ui, label, close: "取消");
        var channels = form.Section();
        int[] values = [color.R, color.G, color.B, color.A];
        var names = new[] { "红色", "绿色", "蓝色", "不透明度" };
        var swatch = new View(Ui.Activity);
        form.Rows.AddView(swatch, -1, Ui.Unit(40));
        void Update() => swatch.Background = Ui.Background(new Android.Graphics.Color(values[0], values[1], values[2], alpha ? values[3] : 255), 10);
        for (var index = 0; index < (alpha ? 4 : 3); index++)
        {
            var channel = index;
            AddSlider(form, channels, names[index], values[index], 0, 255, 255, value => value.ToString("F0"), value =>
            {
                values[channel] = (int)value;
                Update();
            });
        }
        var button = Ui.Button("保存", () =>
        {
            Set(key, $"#{values[0]:X2}{values[1]:X2}{values[2]:X2}" + (alpha ? $"{values[3]:X2}" : ""));
            changed();
            form.Dismiss();
        });
        form.Header.AddView(button, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        Update();
        form.Show();
    }

    private void Audio(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "音频分析", close: "返回");
        var display = form.Section("显示参数");
        AddAudioTrackHeight(form, display, AudioTrackKind.WAVEFORM, "settings_audio_waveform_track_height");
        AddAudioTrackHeight(form, display, AudioTrackKind.SPECTROGRAM, "settings_audio_spectrogram_track_height");
        const string GAIN = "AudioAnalysis.Display.WaveformGain";
        const string BRIGHTNESS = "AudioAnalysis.Display.SpectrumBrightness";
        const string CONTRAST = "AudioAnalysis.Display.SpectrumContrast";
        static string Multiplier(double value) => value.ToString("0.##", CultureInfo.CurrentCulture) + "×";
        AddSlider(form, display, "波形增益", Read(GAIN, 1), .25, 8, 775, Multiplier, value => Set(GAIN, value));
        AddSlider(form, display, "语谱亮度", Math.Log2(Math.Clamp(Read(BRIGHTNESS, 1), .5, 2)), -1, 1, 200,
            value => Multiplier(Math.Pow(2, value)), value => Set(BRIGHTNESS, Math.Pow(2, value)));
        AddSlider(form, display, "语谱对比度", Read(CONTRAST, 1), .25, 4, 375, Multiplier, value => Set(CONTRAST, value));
        form.AddRow(form.Section(), form.LabeledAction("分析参数", () => new AudioRecipePanel(Ui).Show(form),
            "chevronForward", navigation: true));
        AddStepper(form, form.Section("Koumori"), "智能吸附最大距离", "Koumori.MaximumSnapMilliseconds", 250, 1, 1000, 1);
        form.Show(parent);
    }

    private void AddAudioTrackHeight(WorkbenchForm form, LinearLayout section, AudioTrackKind kind, string identifier)
    {
        var heights = screen.AudioTrackHeights;
        var title = Ui.L(AudioTrackHeightPreferences.HeightLabel(kind));
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        var current = Ui.Identify(Ui.Label(""), identifier);
        void Update() => current.Text = $"{title}  {heights.Get(kind)} dp";
        void Change(int direction) => heights.Set(kind, heights.Get(kind) + direction);
        var decrease = Ui.Button("减少", () => Change(-1), symbol: "−");
        decrease.ContentDescription = $"{Ui.L("减少")} {title}";
        var increase = Ui.Button("增加", () => Change(1), symbol: "+");
        increase.ContentDescription = $"{Ui.L("增加")} {title}";
        row.AddView(current, new LinearLayout.LayoutParams(0, -2, 1));
        row.AddView(decrease);
        row.AddView(increase);
        Update();
        heights.Changed += Update;
        form.Closed += () => heights.Changed -= Update;
        form.AddRow(section, row);
    }

    private void Preview(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "预览", close: "返回");
        var rows = form.Section();
        AddSlider(form, rows, "播放音量", Read("Volume", 1), 0, 1, 100,
            value => value.ToString("P0", CultureInfo.CurrentCulture), value => Set("Volume", value));
        Choice(form, rows, "PreviewQuality", "预览质量", ["低清 · 320p", "流畅 · 540p", "标准 · 720p", "高清 · 1080p"], [3, 0, 1, 2], 1);
        AddStepper(form, rows, "字幕前后试听", "SubtitleAuditionMilliseconds", 500, 100, 5000, 100);
        form.Show(parent);
    }

    private double Read(string key, double fallback) => double.TryParse(Host.Settings.At(key)?.ToString(), NumberStyles.Float,
        CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : fallback;

    private void AddStepper(WorkbenchForm form, LinearLayout section, string label, string key, int fallback, int minimum, int maximum, int increment)
    {
        var value = (int)Math.Clamp(Read(key, fallback), minimum, maximum);
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        var current = Ui.Label("");
        void Update() => current.Text = Ui.L(label) + $"  {value} ms";
        void Change(int amount)
        {
            var next = Math.Clamp(value + amount, minimum, maximum);
            if (next != value)
            {
                value = next;
                Set(key, value);
                Update();
            }
        }
        row.AddView(current, new LinearLayout.LayoutParams(0, -2, 1));
        row.AddView(Ui.Button("减少", () => Change(-increment), symbol: "−"));
        row.AddView(Ui.Button("增加", () => Change(increment), symbol: "+"));
        Update();
        form.AddRow(section, row);
    }

    private void AddSlider(WorkbenchForm form, LinearLayout section, string label, double initial, double minimum, double maximum,
        int steps, Func<double, string> format, Action<double> commit)
    {
        var row = Ui.Stack();
        var description = Ui.Label("");
        var slider = new SeekBar(Ui.Activity) { Max = steps, ContentDescription = Ui.L(label) };
        double Value() => minimum + (maximum - minimum) * slider.Progress / steps;
        void Update() => description.Text = Ui.L(label) + "  " + format(Value());
        slider.Progress = (int)Math.Round((Math.Clamp(initial, minimum, maximum) - minimum) / (maximum - minimum) * steps);
        slider.ProgressChanged += (_, _) => Update();
        slider.StopTrackingTouch += (_, _) => commit(Value());
        slider.KeyPress += (_, args) =>
        {
            if (args.Event?.Action == KeyEventActions.Up && args.KeyCode is Keycode.DpadLeft or Keycode.DpadRight)
            {
                commit(Value());
            }
        };
        Update();
        row.AddView(description);
        row.AddView(slider);
        form.AddRow(section, row);
    }

    internal void PostProcess() => new TimingPostProcessorPanel(screen).Show(true);

    private string Gesture(int id, string fallback) =>
        Host.Settings.Rows("ShortcutBindings").FirstOrDefault(r => (int)r.Number("Command", -1) == id).Text("Gesture", fallback);

    private void Shortcuts(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "快捷键", close: "返回");
        var section = form.Section();
        foreach (var shortcut in shortcuts)
        {
            var row = Ui.Stack(true);
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(Ui.Unit(20), Ui.Unit(5), Ui.Unit(20), Ui.Unit(5));
            row.Focusable = true;
            var label = Ui.Label(Ui.L(shortcut.Title), 17);
            label.SetPadding(0, 0, Ui.Unit(8), 0);
            label.ImportantForAccessibility = ImportantForAccessibility.No;
            row.AddView(label, WorkbenchUi.Grow(true));
            var keys = Ui.Stack(true);
            keys.SetGravity(GravityFlags.End | GravityFlags.CenterVertical);
            var scroll = new HorizontalScrollView(Ui.Activity)
            {
                FillViewport = true,
                HorizontalScrollBarEnabled = false,
                ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
            };
            scroll.AddView(keys, -2, -2);
            row.AddView(scroll, WorkbenchUi.Grow(true));
            row.Click += (_, _) => EditShortcut(shortcut, Refresh);
            void Refresh()
            {
                var binding = Gesture(shortcut.Id, shortcut.Gesture);
                row.ContentDescription = Ui.L(shortcut.Title) + ", " + RenderKeycaps(keys, binding);
            }
            Refresh();
            form.AddRow(section, row);
        }
        form.Show(parent);
    }

    private void EditShortcut((int Id, string Title, string Default) shortcut, Action changed)
    {
        var form = new WorkbenchForm(Ui, shortcut.Title, close: "取消");
        var edit = form.Section();
        var preview = Ui.Stack(true);
        preview.SetPadding(Ui.Unit(20), Ui.Unit(8), Ui.Unit(20), Ui.Unit(8));
        preview.SetGravity(GravityFlags.CenterVertical);
        preview.ImportantForAccessibility = ImportantForAccessibility.Yes;
        var draft = Gesture(shortcut.Id, shortcut.Default);
        var text = new EditText(Ui.Activity) { Visibility = ViewStates.Gone, Hint = Ui.L("快捷键") };
        text.SetTextColor(Ui.Foreground);
        text.SetSingleLine();
        var failure = Ui.Label("");
        failure.SetTextColor(WorkbenchDesign.Color("warning", Ui.Dark));
        var recording = true;
        var manual = false;
        TextView capture = null!;
        capture = form.ActionRow("按下要使用的组合键", () =>
        {
            recording = !recording;
            manual = false;
            Render();
        });
        void Render()
        {
            preview.Visibility = manual ? ViewStates.Gone : ViewStates.Visible;
            text.Visibility = manual ? ViewStates.Visible : ViewStates.Gone;
            capture.Text = Ui.L(recording ? "按下要使用的组合键" : "录制快捷键");
            capture.ContentDescription = capture.Text;
            failure.Text = "";
            preview.ContentDescription = RenderKeycaps(preview, draft);
        }
        void Use(string value)
        {
            draft = value;
            manual = recording = false;
            Render();
        }
        form.AddRow(edit, preview);
        edit.AddView(text);
        form.AddRow(edit, capture);
        Add(form, edit, "手动输入", () =>
        {
            text.Text = draft;
            recording = false;
            manual = true;
            Render();
            text.RequestFocus();
        });
        edit.AddView(failure);
        var defaults = form.Section();
        Add(form, defaults, "清除快捷键", () => Use(""));
        Add(form, defaults, "使用默认值", () => Use(shortcut.Default));
        var save = Ui.Button("保存", () =>
        {
            var gesture = ShortcutGesture.Normalize((manual ? text.Text : draft) ?? "");
            if (gesture is null)
            {
                failure.Text = Ui.L("快捷键格式无效，请输入如 cmd+shift+A、Space 或 F8。");
                return;
            }
            if (gesture.Length > 0 && shortcuts.Any(item => item.Id != shortcut.Id &&
                ShortcutGesture.Normalize(Gesture(item.Id, item.Gesture)) == gesture))
            {
                failure.Text = Ui.L("该快捷键已分配给其他命令。");
                return;
            }
            var rows = Host.Settings["ShortcutBindings"]?.DeepClone() as JsonArray ?? [];
            var row = rows.OfType<JsonObject>().FirstOrDefault(item => item.Number("Command") == shortcut.Id);
            if (row is null)
            {
                row = new() { ["Command"] = shortcut.Id };
                rows.Add(row);
            }
            row["Gesture"] = gesture;
            Set("ShortcutBindings", rows);
            changed();
            form.Dismiss();
        });
        form.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        form.CaptureKeys(key =>
        {
            if (!recording || key.KeyCode == Keycode.Back)
            {
                return false;
            }
            if (key.Action == KeyEventActions.Down && key.RepeatCount == 0 && !KeyEvent.IsModifierKey(key.KeyCode))
            {
                if (key.KeyCode == Keycode.Escape)
                {
                    Use(draft);
                }
                else if (ShortcutGesture.FromKey(key) is { } gesture)
                {
                    Use(gesture);
                }
                else { failure.Text = Ui.L("此按键无法用作快捷键。"); }
            }
            return true;
        });
        Render();
        form.Show();
    }

    private string RenderKeycaps(LinearLayout row, string binding)
    {
        row.RemoveAllViews();
        var normalized = ShortcutGesture.Normalize(binding);
        if (string.IsNullOrEmpty(normalized))
        {
            var message = Ui.L(normalized is null ? "此设备不支持此快捷键" : "已禁用");
            var label = Ui.Label(message, 13);
            label.SetTextColor(Ui.Secondary);
            label.ImportantForAccessibility = ImportantForAccessibility.No;
            row.AddView(label, -2, -2);
            return message;
        }
        var keys = normalized.Split('+').Select(KeycapLabel).ToArray();
        foreach (var key in keys)
        {
            if (row.ChildCount > 0)
            {
                var plus = Ui.Label("+", 12);
                plus.SetPadding(Ui.Unit(3), 0, Ui.Unit(3), 0);
                plus.SetTextColor(Ui.Secondary);
                plus.ImportantForAccessibility = ImportantForAccessibility.No;
                row.AddView(plus, -2, -2);
            }
            var cap = Ui.Label(key, 13, true);
            cap.Typeface = Android.Graphics.Typeface.Monospace;
            cap.SetPadding(Ui.Unit(5), Ui.Unit(2), Ui.Unit(5), Ui.Unit(2));
            var background = Ui.Background(Ui.Inset, 4);
            background.SetStroke(Ui.Unit(1), Ui.Line);
            cap.Background = background;
            cap.ImportantForAccessibility = ImportantForAccessibility.No;
            row.AddView(cap, -2, -2);
        }
        return string.Join(" + ", keys);
    }

    private static string KeycapLabel(string key) => key switch
    {
        "CmdOrCtrl" => "Ctrl/⌘", "Control" => "Ctrl", "Left" => "←", "Right" => "→",
        "Up" => "↑", "Down" => "↓", "Back" => "Backspace", "Escape" => "Esc",
        "PageUp" => "Page Up", "PageDown" => "Page Down", "OemComma" => ",", "OemPeriod" => ".",
        "OemPlus" => "+", "OemMinus" => "-", "OemQuestion" => "/", "OemSemicolon" => ";",
        "OemOpenBrackets" => "[", "OemCloseBrackets" => "]", "OemQuotes" => "'",
        "OemPipe" => "\\", "OemTilde" => "`",
        { Length: 2 } when key[0] == 'D' => key[1..],
        _ => key
    };

    internal int? KeyCommand(KeyEvent key)
    {
        var explicitControl = key.IsCtrlPressed && !key.IsMetaPressed ? ShortcutGesture.FromKey(key, false) : null;
        var gesture = ShortcutGesture.FromKey(key);
        int? compatible = null;
        foreach (var shortcut in shortcuts)
        {
            var candidate = ShortcutGesture.Normalize(Gesture(shortcut.Id, shortcut.Gesture));
            if (candidate is null || candidate.Length == 0)
            {
                continue;
            }
            if (candidate == explicitControl)
            {
                return shortcut.Id;
            }
            if (candidate == gesture)
            {
                compatible ??= shortcut.Id;
            }
        }
        if (compatible is null && explicitControl == "Control+Y" &&
            ShortcutGesture.Normalize(Gesture(8, "CmdOrCtrl+Shift+Z")) == "CmdOrCtrl+Shift+Z")
        {
            return 8;
        }
        if (compatible is null && gesture == "Back" && ShortcutGesture.Normalize(Gesture(16, "Delete")) == "Delete")
        {
            return 16;
        }
        return compatible;
    }

    private HashSet<string> SavedPresetIds() => (Host.Settings["savedVideoPresetIds"]?.AsArray() ?? [])
        .Select(value => value?.ToString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void Presets(WorkbenchForm parent)
    {
        var form = new WorkbenchForm(Ui, "压制预设", close: "返回");
        void Render()
        {
            form.Rows.RemoveAllViews();
            var presets = Host.Settings.Rows("exportPresets").ToArray();
            var local = SavedPresetIds();
            var saved = form.Section();
            Add(form, saved, "新建压制预设", () => EditPreset(null));
            foreach (var preset in presets.Where(row => local.Contains(row.Text("id"))))
            {
                var id = preset.Text("id");
                var entry = form.ActionRow(preset.Text("name"), () => EditPreset(preset));
                entry.SetBackgroundColor(Ui.Panel);
                var remove = Ui.Button("删除", () =>
                {
                    local.Remove(id);
                    var remaining = Host.Settings.Rows("exportPresets").Where(row => row.Text("id") != id);
                    StorePresets(new(remaining.Select(row => row.DeepClone()).ToArray()), local);
                });
                form.AddRow(saved, new WorkbenchSwipeRow(Ui, entry, remove));
            }
            if (presets.Where(row => !local.Contains(row.Text("id"))).ToArray() is { Length: > 0 } imported)
            {
                var desktop = form.Section("PC 压制预设");
                foreach (var preset in imported)
                {
                    form.AddRow(desktop, Ui.Label(preset.Text("name")));
                }
            }
        }
        form.Closed += () => Host.Changed -= Render;
        Host.Changed += Render;
        Render();
        form.Show(parent);
    }

    private void EditPreset(JsonObject? preset)
    {
        var id = preset.Text("id", Guid.NewGuid().ToString());
        var form = new WorkbenchForm(Ui, "压制预设", close: "取消");
        var fields = form.Section();
        var name = new EditText(Ui.Activity) { Text = preset.Text("name"), Hint = Ui.L("名称") };
        name.SetTextColor(Ui.Foreground);
        name.SetSingleLine();
        form.AddRow(fields, name);
        var options = new BurnInOptionsForm(Ui, form, fields);
        options.Load(preset);
        var mute = new Switch(Ui.Activity) { Text = Ui.L("移除音频"), Checked = preset.Flag("muteAudio") };
        mute.SetTextColor(Ui.Foreground);
        form.AddRow(fields, mute);
        var save = Ui.Button("保存", () =>
        {
            if (options.Read() is not { } row)
            {
                return;
            }
            row["id"] = id;
            row["name"] = CleanName();
            row["muteAudio"] = mute.Checked;
            var list = Host.Settings["exportPresets"]?.DeepClone().AsArray() ?? [];
            var old = list.OfType<JsonObject>().FirstOrDefault(value => value.Text("id") == id);
            if (old is null)
            {
                list.Add(row);
            }
            else
            {
                list[list.IndexOf(old)] = row;
            }
            var ids = SavedPresetIds();
            ids.Add(id);
            StorePresets(list, ids);
            form.Dismiss();
        });
        string CleanName() => string.Concat((name.Text ?? "").Trim().Normalize().EnumerateRunes().Take(80));
        void Update()
        {
            var label = CleanName();
            save.Enabled = label.Length > 0 && options.Read() is not null && !Host.Settings.Rows("exportPresets")
                .Any(row => row.Text("id") != id && string.Equals(row.Text("name"), label, StringComparison.OrdinalIgnoreCase));
        }
        name.TextChanged += (_, _) => Update();
        options.Changed += Update;
        form.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        Update();
        form.Show();
    }

    private void StorePresets(JsonArray values, IEnumerable<string> saved) => Host.Perform("setVideoPresets", new()
    {
        ["value"] = values, ["savedIds"] = WorkbenchData.List(saved)
    });
}
