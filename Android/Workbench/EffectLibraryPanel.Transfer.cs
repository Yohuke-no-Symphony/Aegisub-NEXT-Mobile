using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class EffectLibraryPanel
{
    internal const string EXPORT_NAME = "AegiNext.aegilibrary";
    private const long MAXIMUM_PACKAGE_BYTES = 1024L * 1024 * 1024;
    private readonly Dictionary<int, string> importDecisions = new();
    private readonly Dictionary<int, (LinearLayout Control, JsonObject Row)> importControls = new();
    private JsonObject? review;
    private string? importStage;
    private string? exportPath;
    private WorkbenchForm? exportForm;
    private TextView? exportStatus;
    private TextView? importConfirm;

    private void AddTransfer()
    {
        var actions = ui.Stack(true);
        var import = ui.Button("导入文件", BeginImport);
        import.Id = Resource.Id.library_import;
        import.Enabled = !busy && review is null;
        import.Background = ui.Background(ui.Panel, Radius);
        var export = ui.Button("导出资源包", OpenExport);
        export.Id = Resource.Id.library_export;
        export.Enabled = !busy;
        export.Background = ui.Background(ui.Panel, Radius);
        actions.AddView(import, new LinearLayout.LayoutParams(0, -2, 1) { RightMargin = Spacing });
        actions.AddView(export, new LinearLayout.LayoutParams(0, -2, 1));
        body.AddView(actions, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        if (review is { } value)
        {
            AddReview(value);
        }
        else if (busy)
        {
            AddLoadingRows();
        }
    }

    private void BeginImport()
    {
        if (busy || review is not null)
        {
            return;
        }
        notice = null;
        SetBusy(form, true);
        Render();
        try
        {
            pick(null);
        }
        catch
        {
            SetBusy(form, false);
            Render();
            throw;
        }
    }

    internal async Task ImportPicked(IReadOnlyList<Uri> uris)
    {
        if (disposed || uris.Count == 0)
        {
            SetBusy(form, false);
            Render();
            return;
        }
        SetBusy(form, true);
        Render();
        string? stage = null;
        try
        {
            var target = NewStage();
            stage = target;
            var token = lifetime.Token;
            var paths = await Task.Run(() => StageInputs(uris, target, token), token);
            var prepared = await QueryAsync("prepareEffectLibraryImport", new() { ["paths"] = WorkbenchData.List(paths) });
            if (disposed)
            {
                return;
            }
            DeleteStage(importStage);
            importStage = stage;
            stage = null;
            SetReview(prepared);
            notice = null;
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                notice = ui.L(error.GetBaseException().Message);
            }
        }
        finally
        {
            DeleteStage(stage);
            SetBusy(form, false);
            Render();
        }
    }

    private async Task<IReadOnlyList<string>> StageInputs(IReadOnlyList<Uri> uris, string stage, CancellationToken token)
    {
        var paths = new List<string>(uris.Count);
        var remaining = MAXIMUM_PACKAGE_BYTES;
        foreach (var uri in uris)
        {
            token.ThrowIfCancellationRequested();
            var name = documents.Name(uri);
            var limit = Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".aegilibrary" or ".aegivoice" or ".aegistyles" => MAXIMUM_PACKAGE_BYTES,
                ".aegiexports" => 4L * 1024 * 1024,
                ".aegieffect" => 8L * 1024 * 1024,
                ".aegifx" => 1024L * 1024,
                ".ass" => 16L * 1024 * 1024,
                _ => throw new InvalidDataException("请选择 AegiNext 资源或 ASS 文件。")
            };
            var folder = Directory.CreateDirectory(Path.Combine(stage, paths.Count.ToString(CultureInfo.InvariantCulture)));
            var file = Path.Combine(folder.FullName, name);
            remaining -= await documents.CopyToStage(uri, file, token, Math.Min(remaining, limit));
            paths.Add(file);
        }
        return paths;
    }

    private void SetReview(JsonObject preview)
    {
        review = preview;
        importDecisions.Clear();
        foreach (var row in preview.Rows("rows"))
        {
            importDecisions.Add((int)row.Number("index"), row.Text("decision", "skip"));
        }
    }

    private void AddReview(JsonObject preview)
    {
        importControls.Clear();
        var panel = ui.Stack();
        panel.Id = Resource.Id.library_review;
        panel.AddView(ui.Label(ui.L("导入预览"), 17, true));
        foreach (var source in preview.Rows("rows").GroupBy(row => row.Text("sourceName")))
        {
            panel.AddView(ui.Label(source.Key, 15, true), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
            foreach (var row in source)
            {
                panel.AddView(ReviewRow(row), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
            }
        }
        if (importDecisions.Count == 0)
        {
            AddStatus(panel, ui.L("暂无可导入资源"));
        }
        importConfirm = ui.Button("确认导入", () => _ = ConfirmImport(preview), true);
        importConfirm.Id = Resource.Id.library_import_confirm;
        UpdateImportConfirmation();
        var cancel = ui.Button("取消", () => _ = CancelImport(), false);
        cancel.Enabled = !busy;
        panel.AddView(new WorkbenchAdaptiveActions(ui, cancel, importConfirm), -1, -2);
        body.AddView(panel, -1, -2);
    }

    private View ReviewRow(JsonObject row)
    {
        var stack = ui.Stack();
        stack.SetPadding(Spacing, Spacing, Spacing, Spacing);
        stack.Background = ui.Background(ui.Panel, Radius);
        var status = row.Text("status") switch
        {
            "new" => "新增资源",
            "identical" => "相同",
            _ => "冲突"
        };
        var heading = ui.Stack(true);
        heading.SetGravity(GravityFlags.CenterVertical);
        heading.AddView(ui.Icon(row.Text("kind") == "style" ? "styles" : "effects", ui.Accent), ui.Unit(20), ui.Unit(22));
        var title = ui.Label(row.Text("name"), 16, true);
        title.SetMaxLines(2);
        heading.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        var state = ui.Label(ui.L(status), 12);
        state.SetTextColor(status == "冲突" ? WorkbenchDesign.Color("warning", ui.Dark) : ui.Secondary);
        heading.AddView(state, -2, -2);
        stack.AddView(heading, -1, -2);
        if (row["conflictingNames"] is JsonArray names && names.Count > 0)
        {
            stack.AddView(ui.Label(string.Join(" · ", names.Select(name => name?.ToString())), 13));
        }
        var explanation = row.Text("conflictReason").ToLowerInvariant() switch
        {
            "different_content" or "differentcontent" => "库中已有内容不同的同名或同标识资源。",
            "multiple_targets" or "multipletargets" => "此项与多个库资源冲突。",
            "multiple_input_versions" or "multipleinputversions" => "同一资源有多个输入版本。",
            "builtin_read_only" or "builtinreadonly" => "内置脚本只读。",
            "voice_model_id" => "声纹模型标识冲突，请选择导入为新版本或跳过。",
            _ => ""
        };
        if (explanation.Length > 0)
        {
            stack.AddView(ui.Label(ui.L(explanation), 13));
        }
        if (row.Text("previousDslId") is { Length: > 0 } previous && previous != row.Text("dslId"))
        {
            stack.AddView(ui.Label($"{previous} → {row.Text("dslId")}", 13));
        }
        foreach (var diagnostic in row.Rows("diagnostics"))
        {
            var message = diagnostic["line"] is { } line ? $"{line} · {diagnostic.Text("message")}" : diagnostic.Text("message");
            var label = ui.Label(message, 13);
            label.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
            stack.AddView(label);
        }
        if (row.Flag("includesFonts"))
        {
            stack.AddView(ui.Label(ui.L("携带字体"), 13));
        }
        if (row.Text("kind") == "voice")
        {
            stack.AddView(ui.Label($"{ui.L("声样")} {row.Number("voiceSampleCount")} · {ui.L("声纹模型")} {row.Number("voiceModelCount")}", 13));
        }
        if (row.Text("kind") == "export_preset")
        {
            stack.AddView(ui.Label(ui.L("压制预设"), 13));
        }
        if (row.Flag("canImport") || row.Flag("canReplace") || row.Flag("canMergeProfile") || row.Flag("canImportAsNewVersion"))
        {
            var index = (int)row.Number("index");
            var control = ui.Stack(true);
            control.SetPadding(ui.Unit(2), ui.Unit(2), ui.Unit(2), ui.Unit(2));
            control.Background = ui.Background(WorkbenchDesign.Color("segmentedControl", ui.Dark), Radius);
            importControls[index] = (control, row);
            DrawDecisions(index);
            stack.AddView(control, -1, -2);
        }
        return stack;
    }

    private void DrawDecisions(int index)
    {
        if (!importControls.TryGetValue(index, out var entry))
        {
            return;
        }
        var (control, row) = entry;
        control.RemoveAllViews();
        if (row.Flag("canImport"))
        {
            AddDecision("导入", "import");
        }
        if (row.Flag("canReplace"))
        {
            AddDecision("替换", "replace");
        }
        if (row.Flag("canMergeProfile"))
        {
            AddDecision("合并角色资料", "mergeProfile");
        }
        if (row.Flag("canImportAsNewVersion"))
        {
            AddDecision("导入为新版本", "asNewVersion");
        }
        AddDecision("跳过", "skip");

        void AddDecision(string title, string option)
        {
            var selected = importDecisions[index] == option;
            var button = ui.Button(title, () => SelectDecision(index, row, option), selected);
            button.TextSize = 13;
            button.Selected = selected;
            button.Enabled = !busy;
            button.SetMinimumHeight(ui.Unit(32));
            button.SetTextColor(form.Foreground);
            if (selected)
            {
                button.Background = ui.Background(WorkbenchDesign.Color("segmentedSelection", ui.Dark), Radius);
            }
            control.AddView(button, new LinearLayout.LayoutParams(0, -2, 1)
            {
                LeftMargin = control.ChildCount == 0 ? 0 : ui.Unit(2)
            });
        }
    }

    private void SelectDecision(int index, JsonObject row, string decision)
    {
        if (decision != "skip" && row["conflictGroupId"] is { } conflictGroup)
        {
            foreach (var alternative in review.Rows("rows").Where(item => JsonNode.DeepEquals(item["conflictGroupId"], conflictGroup)))
            {
                var otherIndex = (int)alternative.Number("index");
                if (otherIndex != index && importDecisions[otherIndex] != "skip")
                {
                    importDecisions[otherIndex] = "skip";
                    DrawDecisions(otherIndex);
                }
            }
        }
        importDecisions[index] = decision;
        DrawDecisions(index);
        UpdateImportConfirmation();
    }

    private void UpdateImportConfirmation() =>
        importConfirm?.Enabled = !busy && importDecisions.Values.Any(decision => decision != "skip");

    private async Task ConfirmImport(JsonObject preview)
    {
        if (busy)
        {
            return;
        }
        SetBusy(form, true);
        Render();
        try
        {
            var decisions = new JsonObject();
            foreach (var (index, choice) in importDecisions)
            {
                decisions[index.ToString(CultureInfo.InvariantCulture)] = choice;
            }
            var result = await CommandAsync("commitEffectLibraryImport", new()
            {
                ["id"] = preview.Text("id"),
                ["decisions"] = decisions
            });
            if (disposed)
            {
                return;
            }
            if (result.Text("status") == "stale" && result["preview"] is JsonObject renewed)
            {
                SetReview(renewed);
                notice = ui.L("资源库已更新，请重新确认导入。");
                library = await QueryAsync("effectLibrary");
                return;
            }
            notice = ui.L("导入完成");
            ClearReview();
            Publish(result["library"]!.AsObject());
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                notice = ui.L(error.GetBaseException().Message);
            }
        }
        finally
        {
            SetBusy(form, false);
            Render();
        }
    }

    private async Task CancelImport()
    {
        if (busy || review is not { } active)
        {
            return;
        }
        SetBusy(form, true);
        try
        {
            await CommandAsync("discardEffectLibraryImport", new() { ["id"] = active.Text("id") });
            notice = null;
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                notice = ui.L(error.GetBaseException().Message);
            }
        }
        finally
        {
            ClearReview();
            SetBusy(form, false);
            Render();
        }
    }

    private void ClearReview()
    {
        review = null;
        importDecisions.Clear();
        importControls.Clear();
        importConfirm = null;
        DeleteStage(importStage);
        importStage = null;
    }

    private void OpenExport()
    {
        if (busy)
        {
            return;
        }
        var detail = Detail("导出资源包");
        exportForm = detail;
        detail.IdentifyContent(Resource.Id.library_export_selection);
        var status = ui.Label("");
        status.Visibility = ViewStates.Gone;
        exportStatus = status;
        var styleBoxes = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        var effectBoxes = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        var presetBoxes = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        var fonts = new CheckBox(ui.Activity) { Text = ui.L("携带字体") };
        var save = ui.Button("保存资源包", () => _ = PrepareExport(detail, status, Selected(styleBoxes), Selected(effectBoxes), Selected(presetBoxes), fonts.Checked));
        var presets = ui.Button("单独导出压制预设", () => _ = PrepareExport(detail, status, [], [], Selected(presetBoxes), false, true));
        presets.Id = Resource.Id.library_export_presets;
        save.Id = Resource.Id.library_export_save;
        var missing = ui.Label("");
        bool? fontPreference = null;
        var updating = false;
        var available = library["fontFamilies"] is JsonArray families
            ? families.Select(value => value?.ToString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var styleFamilies = library.Rows("stylePresets").ToDictionary(item => item.Text("id"), item => item["style"].Text("fontFamily"));
        fonts.SetTextColor(form.Foreground);
        fonts.CheckedChange += (_, args) =>
        {
            if (!updating)
            {
                fontPreference = args.IsChecked;
            }
        };
        TextView all = null!;
        TextView none = null!;
        all = ui.Button("全选", () => CheckAll(true));
        all.Id = Resource.Id.library_export_all;
        none = ui.Button("全不选", () => CheckAll(false));
        var buttons = ui.Stack(true);
        var line = ui.Unit(20.4f);
        var rowHeight = ui.Unit(WorkbenchDesign.Metric("libraryHeaderHeight"));
        foreach (var button in new[] { all, none, save, presets })
        {
            button.TextSize = 15;
            button.SetIncludeFontPadding(false);
            button.SetMinimumHeight(ui.Unit(38));
            button.SetMinimumWidth(ui.Unit(WorkbenchDesign.Metric("libraryActionWidth")));
            button.SetPadding(Spacing, 0, Spacing, 0);
            button.SetTextColor(button == save ? Android.Graphics.Color.White : ui.Accent);
            button.Background = ui.Background(button == save ? ui.Accent : ui.Panel, Radius);
        }
        buttons.AddView(all, -2, -2);
        buttons.AddView(none, new LinearLayout.LayoutParams(-2, -2) { LeftMargin = ui.Unit(8) });
        detail.Rows.AddView(ui.Strip(buttons), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        detail.Rows.AddView(save, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        detail.Rows.AddView(presets, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        AddChoices("个人样式", library.Rows("stylePresets"), styleBoxes);
        AddChoices("个人特效", library.Rows("effectPresets").Where(item => !IsBuiltin(item)), effectBoxes);
        AddChoices("压制预设", library.Rows("exportPresets"), presetBoxes);
        fonts.TextSize = detail.TextSize;
        fonts.SetMinimumHeight(rowHeight);
        detail.Rows.AddView(fonts, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        missing.SetIncludeFontPadding(false);
        missing.TextSize = 13;
        missing.SetPadding(0, 0, 0, 0);
        missing.SetMinimumHeight(ui.Unit(15.6f));
        missing.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        detail.Rows.AddView(missing, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        detail.Rows.AddView(status, -1, -2);
        detail.Closed += () =>
        {
            if (ReferenceEquals(exportForm, detail))
            {
                exportForm = null;
                exportStatus = null;
            }
        };
        UpdateSelection();
        detail.Show(form);

        void AddChoices(string title, IEnumerable<JsonObject> entries, Dictionary<string, CheckBox> boxes)
        {
            var group = ui.Stack();
            group.Background = ui.Background(ui.Panel, WorkbenchDesign.Metric("libraryRadius"));
            group.SetPadding(Spacing, Spacing, Spacing, Spacing);
            detail.Rows.AddView(group, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
            var heading = ui.Label(ui.L(title), detail.TextSize, true);
            heading.SetPadding(0, 0, 0, 0);
            heading.SetIncludeFontPadding(false);
            group.AddView(heading, -1, line);
            foreach (var preset in entries)
            {
                var box = new CheckBox(ui.Activity) { Text = preset.Text("name") };
                box.SetTextColor(form.Foreground);
                box.CheckedChange += (_, _) =>
                {
                    if (!updating)
                    {
                        UpdateSelection();
                    }
                };
                box.TextSize = detail.TextSize;
                box.SetMinimumHeight(rowHeight);
                group.AddView(box, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Spacing });
                boxes.Add(preset.Text("id"), box);
            }
            if (boxes.Count == 0)
            {
                var empty = ui.Label(ui.L("暂无资源"), detail.TextSize);
                empty.SetPadding(0, 0, 0, 0);
                empty.SetTextColor(ui.Secondary);
                empty.SetIncludeFontPadding(false);
                group.AddView(empty, new LinearLayout.LayoutParams(-1, line) { TopMargin = Spacing });
            }
        }

        void CheckAll(bool check)
        {
            updating = true;
            foreach (var box in styleBoxes.Values.Concat(effectBoxes.Values).Concat(presetBoxes.Values))
            {
                box.Checked = check;
            }
            updating = false;
            UpdateSelection();
        }

        void UpdateSelection()
        {
            var selected = Selected(styleBoxes);
            var unavailable = selected.Select(id => styleFamilies[id]).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(family => !available.Contains(family)).ToArray();
            updating = true;
            fonts.Enabled = selected.Length > 0 && unavailable.Length == 0;
            fonts.Checked = fonts.Enabled && fontPreference != false;
            updating = false;
            missing.Text = unavailable.Length > 0 ? $"{ui.L("缺少库内字体")} · {string.Join(", ", unavailable)}" : "";
            missing.Visibility = unavailable.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
            var hasPresets = presetBoxes.Values.Any(box => box.Checked);
            presets.Visibility = hasPresets ? ViewStates.Visible : ViewStates.Gone;
            save.Enabled = selected.Length > 0 || effectBoxes.Values.Any(box => box.Checked) || hasPresets;
            none.Enabled = save.Enabled;
            all.Enabled = styleBoxes.Count + effectBoxes.Count + presetBoxes.Count > 0;
        }
    }

    private static string[] Selected(Dictionary<string, CheckBox> boxes) => boxes.Where(item => item.Value.Checked)
        .Select(item => item.Key).ToArray();

    private async Task PrepareExport(WorkbenchForm detail, TextView status, string[] styleIds, string[] effectIds,
        string[] presetIds, bool fonts, bool presetsOnly = false)
    {
        if (busy || styleIds.Length + effectIds.Length + presetIds.Length == 0)
        {
            return;
        }
        SetBusy(detail, true);
        status.Text = ui.L("正在生成资源包…");
        status.Visibility = ViewStates.Visible;
        string? stage = null;
        try
        {
            stage = NewStage();
            var path = Path.Combine(stage, presetsOnly ? "AegiNext.aegiexports" : EXPORT_NAME);
            await CommandAsync("exportEffectLibrary", new()
            {
                ["revision"] = library["revision"]?.DeepClone(),
                ["styleIds"] = WorkbenchData.List(styleIds),
                ["effectIds"] = WorkbenchData.List(effectIds),
                ["exportPresetIds"] = WorkbenchData.List(presetIds),
                ["includeFonts"] = fonts,
                ["path"] = path
            });
            if (disposed)
            {
                return;
            }
            status.Visibility = ViewStates.Gone;
            exportPath = path;
            pick(path);
            stage = null;
        }
        catch (Exception error)
        {
            exportPath = null;
            SetBusy(detail, false);
            if (!disposed)
            {
                status.Text = ui.L(error.GetBaseException().Message);
                status.Visibility = ViewStates.Visible;
            }
        }
        finally
        {
            DeleteStage(stage);
        }
    }

    internal async Task ExportPicked(Uri? destination)
    {
        var path = exportPath;
        exportPath = null;
        var detail = exportForm;
        try
        {
            if (destination is not null && path is not null)
            {
                await Task.Run(() =>
                {
                    using var input = File.OpenRead(path);
                    documents.Write(destination, input.CopyTo);
                });
                if (!disposed)
                {
                    notice = ui.L("资源包已保存");
                    if (exportStatus is { } status)
                    {
                        status.Text = notice;
                        status.Visibility = ViewStates.Visible;
                    }
                }
            }
        }
        finally
        {
            DeleteStage(Path.GetDirectoryName(path));
            if (detail is not null)
            {
                SetBusy(detail, false);
            }
            Render();
        }
    }

    private string NewStage() => Directory.CreateDirectory(Path.Combine(cache, Guid.NewGuid().ToString("N"))).FullName;

    internal static void DeleteStage(string? path)
    {
        if (path is not null)
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (IOException)
            {
            }
        }
    }
}
