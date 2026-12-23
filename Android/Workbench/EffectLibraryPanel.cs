using Android.Views;
using Android.Widget;
using Android.Text;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class EffectLibraryPanel
{
    private readonly WorkbenchUi ui;
    private readonly DocumentStore documents;
    private readonly string directory;
    private readonly string cache;
    private readonly Action<string?> pick;
    private readonly Action changed;
    private readonly WorkbenchForm form;
    private readonly LinearLayout tabs;
    private readonly LinearLayout body;
    private readonly MobileEngineSession session = new();
    private readonly CancellationTokenSource lifetime = new();
    private JsonObject library = new();
    private string page = "styles";
    private bool showing;
    private bool disposed;
    private bool busy;
    private string? notice;
    private EffectScriptLibraryEditor? scriptEditor;

    internal EffectLibraryPanel(WorkbenchUi ui, DocumentStore documents, string directory, string cache, Action<string?> pick, Action changed)
    {
        this.ui = ui;
        this.documents = documents;
        this.directory = directory;
        this.cache = cache;
        this.pick = pick;
        this.changed = changed;
        form = new(ui, "资源库", scroll: false, fullScreen: true);
        form.IdentifyContent(Resource.Id.library_screen);
        form.CloseButton.Id = Resource.Id.library_close;
        form.Closed += OnClosed;
        tabs = ui.Stack(true);
        tabs.BaselineAligned = false;
        tabs.SetPadding(ui.Unit(2), ui.Unit(2), ui.Unit(2), ui.Unit(2));
        tabs.Background = ui.Background(WorkbenchDesign.Color("segmentedControl", ui.Dark), Radius);
        form.Rows.AddView(tabs, -1, -2);
        body = ui.Stack();
        form.Rows.AddView(ui.Scroll(body), new LinearLayout.LayoutParams(-1, 0, 1) { TopMargin = Spacing });
    }

    internal event Action? Closed;

    private int Spacing => ui.Unit(WorkbenchDesign.Metric("librarySpacing"));
    private static float Radius => WorkbenchDesign.Metric("libraryRadius");

    internal async Task Show(JsonObject options)
    {
        if (disposed || busy)
        {
            return;
        }
        if (options.Text("page") is "styles" or "effects" or "voices" or "videoPresets" or "transfer")
        {
            page = options.Text("page");
        }
        if (!showing)
        {
            form.Show();
            showing = true;
        }
        SetBusy(form, true);
        Render();
        try
        {
            library = await QueryAsync("effectLibrary");
            if (page == "voices")
            {
                voices = await QueryAsync("voices", VoiceOptions());
            }
        }
        catch (Exception error)
        {
            notice = ui.L(error.GetBaseException().Message);
            return;
        }
        finally
        {
            SetBusy(form, false);
            Render();
        }
        if (disposed)
        {
            return;
        }
        var preset = options["preset"] as JsonObject;
        var editor = options.Text("editor");
        if (Guid.TryParse(preset.Text("id"), out _) && (editor == "style" || options.Flag("edit")))
        {
            var actual = library.Rows(editor == "style" ? "stylePresets" : "effectPresets")
                .FirstOrDefault(item => item.Text("id") == preset.Text("id"));
            if (actual is null)
            {
                notice = ui.L("个人资源已不存在。");
                Render();
                return;
            }
            preset = actual;
        }
        if (editor == "script")
        {
            OpenScript(preset, options.Flag("edit"));
        }
        else if (editor == "style")
        {
            OpenStyle(preset);
        }
    }

    private void Render()
    {
        if (disposed)
        {
            return;
        }
        tabs.RemoveAllViews();
        AddTab("styles", "样式", Resource.Id.library_styles);
        AddTab("effects", "特效脚本", Resource.Id.library_effects);
        AddTab("voices", "角色声库", Resource.Id.library_voices);
        AddTab("videoPresets", "压制预设", Resource.Id.library_videoPresets);
        AddTab("transfer", "导入与导出", Resource.Id.library_transfer);
        body.RemoveAllViews();
        if (notice is { Length: > 0 })
        {
            AddStatus(body, notice);
        }
        switch (page)
        {
            case "styles":
                AddStyles();
                break;
            case "effects":
                AddScripts();
                break;
            case "voices":
                AddVoices();
                break;
            case "videoPresets":
                AddVideoPresets();
                break;
            case "transfer":
                AddTransfer();
                break;
        }
    }

    private void AddTab(string key, string title, int id)
    {
        var selected = page == key;
        var button = ui.Button(title, () =>
        {
            StopVoice();
            page = key;
            if (key == "voices")
            {
                _ = VoiceOperation();
            }
            Render();
        }, selected);
        button.Id = id;
        button.Selected = selected;
        button.Enabled = !busy;
        button.SetMaxLines(2);
        button.SetPadding(ui.Unit(3), ui.Unit(3), ui.Unit(3), ui.Unit(3));
        button.SetAutoSizeTextTypeUniformWithConfiguration(12, 15, 1, (int)Android.Util.ComplexUnitType.Sp);
        button.SetMinimumHeight(ui.Unit(WorkbenchDesign.Metric("libraryTabHeight")));
        button.SetTextColor(form.Foreground);
        if (selected)
        {
            button.Background = ui.Background(WorkbenchDesign.Color("segmentedSelection", ui.Dark), Radius);
        }
        tabs.AddView(button, new LinearLayout.LayoutParams(0, -1, 1) { LeftMargin = tabs.ChildCount == 0 ? 0 : ui.Unit(2) });
    }

    private void AddStyles()
    {
        AddAction(body, "新建样式", () => OpenStyle(null), Resource.Id.library_new_style);
        if (busy && library.Count == 0)
        {
            AddLoadingRows();
            return;
        }
        var styles = library.Rows("stylePresets").ToArray();
        if (styles.Length == 0)
        {
            AddStatus(body, ui.L("暂无样式"));
            return;
        }
        AddPresetGroup("个人样式", "styles", "暂无样式", styles, preset => OpenStyle(preset), style => style["style"].Text("fontFamily"));
    }

    private void AddScripts()
    {
        AddAction(body, "新建脚本", () => OpenScript(null, true), Resource.Id.library_new_effect);
        if (busy && library.Count == 0)
        {
            AddLoadingRows();
            return;
        }
        var effects = library.Rows("effectPresets").ToArray();
        AddPresetGroup("个人特效", "effects", "暂无特效", effects.Where(effect => !IsBuiltin(effect)), preset => OpenScript(preset, true));
        AddPresetGroup("内置特效", "effects", "暂无特效", effects.Where(IsBuiltin), preset => OpenScript(preset, false));
    }

    private void AddLoadingRows()
    {
        var fill = WorkbenchDesign.Color("separator", ui.Dark);
        var textHeight = WorkbenchDesign.Metric("libraryPlaceholderTextHeight");
        for (var index = 0; index < 3; index++)
        {
            var row = ui.Stack(true);
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(Spacing, 0, Spacing, 0);
            row.Background = ui.Background(ui.Panel, Radius);
            row.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
            var icon = new View(ui.Activity) { Background = ui.Background(fill, 4) };
            row.AddView(icon, new LinearLayout.LayoutParams(ui.Unit(20), ui.Unit(20)) { RightMargin = Spacing });
            var text = new View(ui.Activity) { Background = ui.Background(fill, textHeight / 2) };
            row.AddView(text, ui.Unit(WorkbenchDesign.Metric("libraryPlaceholderTextWidth")), ui.Unit(textHeight));
            body.AddView(row, new LinearLayout.LayoutParams(-1, ui.Unit(WorkbenchDesign.Metric("libraryHeaderHeight")))
            {
                BottomMargin = Spacing
            });
        }
    }

    private void AddPresetGroup(string title, string icon, string empty, IEnumerable<JsonObject> entries,
        Action<JsonObject> open, Func<JsonObject, string>? detail = null)
    {
        body.AddView(ui.Label(ui.L(title), 16, true), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        var presets = entries.ToArray();
        foreach (var preset in presets)
        {
            var caption = detail?.Invoke(preset);
            var action = ui.Stack(true);
            action.SetGravity(GravityFlags.CenterVertical);
            action.SetPadding(Spacing, 0, Spacing, 0);
            action.SetMinimumHeight(ui.Unit(WorkbenchDesign.Metric("libraryHeaderHeight")));
            action.Background = ui.Background(ui.Panel, Radius);
            action.ContentDescription = preset.Text("name");
            action.Focusable = true;
            action.Click += (_, _) => ui.Run(() => open(preset));
            if (preset.Text("id") == "builtin:fade-in")
            {
                action.Id = Resource.Id.library_builtin_fadein;
            }
            action.Enabled = !busy;
            action.AddView(ui.Icon(icon, ui.Accent), ui.Unit(20), ui.Unit(22));
            var label = ui.Label(preset.Text("name"), 16);
            label.SetSingleLine();
            label.Ellipsize = TextUtils.TruncateAt.End;
            label.ImportantForAccessibility = ImportantForAccessibility.No;
            action.AddView(label, new LinearLayout.LayoutParams(0, -2, 1));
            if (caption is { Length: > 0 })
            {
                var detailLabel = ui.Label(caption, 12);
                detailLabel.SetTextColor(ui.Secondary);
                detailLabel.SetSingleLine();
                detailLabel.SetMaxWidth(ui.Unit(120));
                detailLabel.Ellipsize = TextUtils.TruncateAt.End;
                detailLabel.ImportantForAccessibility = ImportantForAccessibility.No;
                action.AddView(detailLabel, -2, -2);
            }
            action.AddView(ui.Icon("chevronForward", ui.Secondary, 16), ui.Unit(16), ui.Unit(22));
            body.AddView(action, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        }
        if (presets.Length == 0)
        {
            AddStatus(body, ui.L(empty));
        }
    }

    private void AddAction(LinearLayout group, string label, Action action, int id)
    {
        var button = ui.Button(label, action);
        button.Id = id;
        button.SetMinimumWidth(ui.Unit(WorkbenchDesign.Metric(id == Resource.Id.library_new_videoPreset
            ? "libraryPresetActionWidth" : "libraryActionWidth")));
        button.TextSize = 15;
        button.Enabled = !busy;
        button.SetTextColor(ui.Accent);
        button.Background = ui.Background(ui.Panel, Radius);
        group.AddView(button, new LinearLayout.LayoutParams(-2, -2) { BottomMargin = Spacing });
    }

    private void AddStatus(LinearLayout parent, string message)
    {
        var label = ui.Label(message);
        label.SetTextColor(ui.Secondary);
        parent.AddView(label, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
    }

    private void OpenScript(JsonObject? preset, bool editable)
    {
        if (busy)
        {
            return;
        }
        scriptEditor = new(ui, form, directory, preset, editable, library, SaveEffect, DeleteEffect);
        scriptEditor.Closed += () => scriptEditor = null;
        scriptEditor.Show();
    }

    private Task SaveEffect(JsonObject options) => MutateAsync("saveLibraryEffect", options);

    private Task DeleteEffect(string id) => MutateAsync("deleteLibraryPreset", new() { ["presetId"] = id, ["itemKind"] = "effect" });

    private static bool IsBuiltin(JsonObject preset) => preset.Text("id").StartsWith("builtin:", StringComparison.Ordinal);

    private async Task MutateAsync(string kind, JsonObject options)
    {
        var updated = await CommandAsync(kind, options);
        Publish(updated);
    }

    private void Publish(JsonObject updated)
    {
        if (!disposed)
        {
            library = updated;
            Render();
            ui.Run(changed);
        }
    }

    private Task<JsonObject> QueryAsync(string kind, JsonObject? options = null) => EngineAsync(kind, options, false);

    private Task<JsonObject> CommandAsync(string kind, JsonObject? options = null) => EngineAsync(kind, options, true);

    private Task<JsonObject> EngineAsync(string kind, JsonObject? options, bool command)
    {
        var request = options ?? new();
        request["kind"] = kind;
        request["directory"] = directory;
        var input = EngineJson.Bytes(request);
        return Task.Run(() => EngineJson.Object(command ? session.Command(input) : session.Query(input)), lifetime.Token);
    }

    private void SetBusy(WorkbenchForm target, bool active)
    {
        busy = active;
        if (!disposed)
        {
            target.SetCancelable(!active);
            target.CloseButton.Enabled = !active;
        }
    }

    private WorkbenchForm Detail(string title, bool scroll = true)
    {
        var detail = new WorkbenchForm(ui, title, close: "返回", scroll: scroll, fullScreen: true);
        detail.CloseButton.Id = Resource.Id.library_back;
        return detail;
    }

    internal void PausePreview() => scriptEditor?.PausePreview();

    internal void Close() => form.Dismiss();

    private void OnClosed()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        lifetime.Cancel();
        StopVoice();
        DeleteStage(importStage);
        // A recreated activity receives the picker result and its staging path.
        if (!ui.Activity.IsChangingConfigurations)
        {
            DeleteStage(Path.GetDirectoryName(exportPath));
        }
        _ = Task.Run(() =>
        {
            session.Dispose();
            lifetime.Dispose();
        });
        Closed?.Invoke();
    }
}
