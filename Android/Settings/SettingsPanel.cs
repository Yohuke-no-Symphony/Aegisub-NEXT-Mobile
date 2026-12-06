using Android.Views;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SettingsPanel(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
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
    private static readonly (string Key, string Name, string Value)[] timing =
    [
        ("LeadInEnabled", "启用入点延伸", "true"), ("LeadInMilliseconds", "入点延伸毫秒", "100"), ("LeadOutEnabled", "启用出点延伸", "true"),
        ("LeadOutMilliseconds", "出点延伸毫秒", "350"), ("AdjacencyEnabled", "相邻字幕处理", "true"), ("MaximumGapMilliseconds", "最大间隙", "300"),
        ("MaximumOverlapMilliseconds", "最大重叠", "50"), ("BiasPercent", "偏移百分比", "90"), ("KeyframeSnapEnabled", "关键帧吸附", "true"),
        ("StartBeforeMilliseconds", "入点前", "200"), ("StartAfterMilliseconds", "入点后", "150"), ("EndBeforeMilliseconds", "出点前", "200"), ("EndAfterMilliseconds", "出点后", "250")
    ];

    internal void Show()
    {
        Ui.Choose("设置", [
            ("快捷键", Shortcuts), ("配色", Colors), ("外观和语言", Appearance), ("事件后续处理器", () => TimingSettings(false)),
            ("音频分析", Audio), ("预览", () => Ui.Choose("预览", [
                ("预览质量", () => Choice("PreviewQuality", "预览质量", ["低清 · 320p", "流畅 · 540p", "标准 · 720p", "高清 · 1080p"], [3, 0, 1, 2])),
                ("音量", () => Number("Volume", "音量", 1, 0, 1)),
                ("试听时长", () => Number("SubtitleAuditionMilliseconds", "试听时长", 500, 1, 60000, true))
            ])), ("压制预设", Presets), ("导入设置", () => Host.Perform("importSettings")), ("导出设置", () => Host.Perform("exportSettings"))
        ]);
    }

    private void Set(string key, JsonNode value) => Host.Perform("setSetting", new() { ["key"] = key, ["value"] = value });

    private void Choice(string key, string title, string[] titles, int[] values)
    {
        Ui.Choose(title, titles.Select((label, index) => (label, (Action)(() => Set(key, JsonValue.Create(values[index])!)))));
    }

    private void Number(string key, string title, double initial, double min, double max, bool integer = false)
    {
        Ui.Prompt(title, Host.Settings.At(key)?.ToString() ?? initial.ToString(CultureInfo.InvariantCulture), text =>
        {
            var value = double.Parse(text, CultureInfo.InvariantCulture);
            if (!double.IsFinite(value) || value < min || value > max || integer && Math.Truncate(value) != value)
            {
                throw new ArgumentOutOfRangeException(title, $"{min} – {max}");
            }
            Set(key, integer ? JsonValue.Create(checked((int)value))! : JsonValue.Create(value)!);
        });
    }

    private void Appearance()
    {
        Ui.Choose("外观和语言", [
            ("外观", () => Choice("Theme", "外观", ["跟随系统", "浅色", "深色"], [0, 1, 2])),
            ("语言", () => Ui.Choose("语言", [("跟随系统", () => Set("Language", "system")), ("简体中文", () => Set("Language", "zh-CN")), ("English", () => Set("Language", "en-US"))]))
        ]);
    }

    private void Colors()
    {
        var rows = new[]
        {
            ("AccentColor","强调色","#52B6B4"),("AudioGraph.Waveform","波形","#79D5DBB0"),("AudioGraph.Low","语谱低能量","#212537"),
            ("AudioGraph.Mid","语谱中能量","#3F7EBA"),("AudioGraph.High","语谱高能量","#FFBB68"),("TimelineClips.SelectedClip","选中的片段","#397D8B"),
            ("TimelineClips.InactiveClip","未选中的片段","#445168"),("TimelineClips.StartLine","入点","#79D5DB"),("TimelineClips.EndLine","出点","#F2B873")
        };
        Ui.Choose("配色", rows.Select(r => (r.Item2, (Action)(() => Ui.Prompt(r.Item2, Host.Settings.At(r.Item1)?.ToString() ?? r.Item3, v =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(v, "^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$"))
            {
                throw new FormatException("#RRGGBB / #RRGGBBAA");
            }
            Set(r.Item1, v);
        })))));
    }

    private void Audio()
    {
        Ui.Choose("音频分析", [
            ("波形增益", () => Number("AudioAnalysis.Display.WaveformGain", "波形增益", 1, 0.25, 8)),
            ("语谱亮度", () => Number("AudioAnalysis.Display.SpectrumBrightness", "语谱亮度", 1, 0.5, 2)),
            ("语谱对比度", () => Number("AudioAnalysis.Display.SpectrumContrast", "语谱对比度", 1, 0.25, 4)),
            ("最大吸附距离", () => Number("Koumori.MaximumSnapMilliseconds", "最大吸附距离", 250, 1, 1000, true)),
            ("分析参数", () => new AudioRecipePanel(Ui).Show())
        ]);
    }

    internal void PostProcess() => TimingSettings(true);
    private void TimingSettings(bool run)
    {
        var choices = timing.Select(row =>
        {
            var path = "TimingPostProcessor.Options." + row.Key;
            var current = Host.Settings.At(path)?.ToString() ?? row.Value;
            return (Ui.L(row.Name) + "   " + current, (Action)(() =>
            {
                if (bool.TryParse(current, out var enabled))
                {
                    Set(path, !enabled);
                }
                else
                {
                    Number(path, row.Name, int.Parse(row.Value), 0, row.Key == "BiasPercent" ? 100 : 60000, true);
                }
            }));
        }).ToList();
        if (run)
        {
            choices.Add(("应用", () =>
            {
                var map = new JsonObject();
                foreach (var row in timing)
                {
                    var value = Host.Settings.At("TimingPostProcessor.Options." + row.Key)?.DeepClone() ?? JsonNode.Parse(row.Value);
                    map[char.ToLowerInvariant(row.Key[0]) + row.Key[1..]] = value;
                }
                Ui.Command("applyTimingPostProcessor", new()
                {
                    ["parameters"] = map
                });
            }
            ));
        }
        Ui.Choose("事件后续处理器", choices);
    }

    private string Gesture(int id, string fallback) =>
        Host.Settings.Rows("ShortcutBindings").FirstOrDefault(r => (int)r.Number("Command", -1) == id).Text("Gesture", fallback);

    private void Shortcuts()
    {
        Ui.Choose("快捷键", shortcuts.Select(s =>
        {
            var current = Gesture(s.Id, s.Gesture);
            return (Ui.L(s.Title) + "    " + current, (Action)(() => Ui.Prompt(s.Title, current, written =>
            {
                var gesture = written.Trim();
                if (gesture.Length > 0 && shortcuts.Any(t => t.Id != s.Id && string.Equals(Gesture(t.Id, t.Gesture), gesture, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException(Ui.L("快捷键冲突"));
                }
                var rows = Host.Settings["ShortcutBindings"]?.DeepClone() as JsonArray ?? new();
                var row = rows.OfType<JsonObject>().FirstOrDefault(r => r.Number("Command") == s.Id);
                if (row == null)
                {
                    row = new()
                    {
                        ["Command"] = s.Id
                    };
                    rows.Add(row);
                }
                row["Gesture"] = gesture;
                Set("ShortcutBindings", rows);
            })));
        }));
    }

    internal int? KeyCommand(KeyEvent key)
    {
        var name = key.KeyCode switch
        {
            Keycode.DpadLeft => "Left",
            Keycode.DpadRight => "Right",
            Keycode.DpadUp => "Up",
            Keycode.DpadDown => "Down",
            Keycode.Space => "Space",
            Keycode.Enter or Keycode.NumpadEnter => "Enter",
            Keycode.Del or Keycode.ForwardDel => "Delete",
            Keycode.Comma => "OemComma",
            Keycode.Period => "OemPeriod",
            Keycode.Escape => "Escape",
            _ => key.KeyCode.ToString()
        };
        var gesture = (key.IsCtrlPressed || key.IsMetaPressed ? "CmdOrCtrl+" : "") + (key.IsAltPressed ? "Alt+" : "") +
            (key.IsShiftPressed ? "Shift+" : "") + name;
        var parts = gesture.Split('+').Order(StringComparer.OrdinalIgnoreCase);
        foreach (var shortcut in shortcuts)
        {
            var candidate = Gesture(shortcut.Id, shortcut.Gesture).Split('+').Select(p => p.Trim().ToUpperInvariant() switch
            {
                "CTRL" or "CMD" or "CONTROL" or "COMMAND" or "CMDORCTRL" => "CmdOrCtrl",
                _ => p.Trim()
            });
            if (candidate.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(parts, StringComparer.OrdinalIgnoreCase))
            {
                return shortcut.Id;
            }
        }
        return null;
    }

    private void Presets()
    {
        var presets = Host.Settings["exportPresets"] as JsonArray ?? [];
        var rows = presets.OfType<JsonObject>().Select(p => (p.Text("name"), (Action)(() =>
            Ui.Choose(p.Text("name"), [("编辑", () => EditPreset(p)), ("删除", () =>
            {
                var copy = new JsonArray(presets.OfType<JsonObject>().Where(v => v.Text("id") != p.Text("id")).Select(v => v.DeepClone()).ToArray());
                Set("exportPresets", copy);
            })])))).ToList();
        rows.Add(("新建预设", () => EditPreset(null)));
        Ui.Choose("压制预设", rows);
    }

    private void EditPreset(JsonObject? preset)
    {
        Ui.Fields("压制预设", [("名称", preset.Text("name")), ("输出高度", preset.Text("height")), ("视频码率", preset.Text("videoBitrate","7000000")),
            ("音频码率", preset.Text("audioBitrate","160000"))], v =>
        {
            if (string.IsNullOrWhiteSpace(v[0]))
            {
                throw new ArgumentException(Ui.L("名称"));
            }
            var list = Host.Settings["exportPresets"]?.DeepClone() as JsonArray ?? new();
            var row = list.OfType<JsonObject>().FirstOrDefault(r => r.Text("id") == preset.Text("id"));
            if (row == null)
            {
                row = new()
                {
                    ["id"] = Guid.NewGuid().ToString(),
                    ["quality"] = "balanced"
                };
                list.Add(row);
            }
            row["name"] = v[0];
            row["height"] = string.IsNullOrWhiteSpace(v[1]) ? null : int.Parse(v[1]);
            row["videoBitrate"] = int.Parse(v[2]);
            row["audioBitrate"] = int.Parse(v[3]);
            Set("exportPresets", list);
        });
    }
}
