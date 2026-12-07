using Android.Text;
using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class EffectLibraryPanel
{
    private void OpenStyle(JsonObject? preset)
    {
        if (busy)
        {
            return;
        }
        var detail = Detail(preset is null ? "新建样式" : "编辑样式");
        var name = new EditText(ui.Activity)
        {
            Id = Resource.Id.library_name,
            Text = preset.Text("name"),
            Hint = ui.L("样式名称"),
            ContentDescription = ui.L("样式名称"),
            InputType = InputTypes.ClassText
        };
        name.SetSingleLine();
        var draft = preset?["style"]?.DeepClone().AsObject() ?? new JsonObject();
        var edits = new JsonObject();
        var status = ui.Label("");
        status.Visibility = ViewStates.Gone;
        var format = ui.Button("文字格式", OpenFormat);
        TextView? delete = null;
        TextView? save = null;
        save = ui.Button("保存", () =>
        {
            var patch = edits.DeepClone().AsObject();
            if (patch.ContainsKey("shadowX") || patch.ContainsKey("shadowY"))
            {
                patch["shadowX"] = draft.Number("shadowX", 2);
                patch["shadowY"] = draft.Number("shadowY", 2);
            }
            var request = new JsonObject { ["name"] = name.Text?.Trim(), ["style"] = patch };
            if (preset is not null)
            {
                request["presetId"] = preset.Text("id");
            }
            _ = Apply("saveLibraryStyle", request);
        });
        save.Id = Resource.Id.library_save;
        detail.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        if (preset is not null)
        {
            delete = ui.Button("删除样式", () => ui.Confirm("移除个人样式？", () => _ = Apply("deleteLibraryPreset",
                new() { ["presetId"] = preset.Text("id"), ["itemKind"] = "style" })));
        }
        detail.Rows.AddView(name, -1, ui.Unit(44));
        detail.Rows.AddView(format, -1, -2);
        detail.Rows.AddView(status, -1, -2);
        if (delete is not null)
        {
            detail.Rows.AddView(delete, -1, -2);
        }
        name.TextChanged += (_, _) => UpdateSave();
        UpdateSave();
        detail.CaptureClose(() => RequestDraftClose(ui, detail, (name.Text?.Trim() ?? "") != preset.Text("name") || edits.Count > 0));
        detail.Show(form);

        void OpenFormat()
        {
            var formatPage = Detail("文字格式");
            var changes = new JsonObject();
            var families = (library["fontFamilies"] as JsonArray)?.Select(value => value?.ToString() ?? "");
            var fields = new SubtitleStyleFields(ui, draft, changes, libraryFonts: families);
            fields.AddTo(formatPage.Rows);
            var accept = ui.Button("应用", () =>
            {
                foreach (var (field, value) in fields.CaptureChanges())
                {
                    draft[field] = value?.DeepClone();
                    if (JsonNode.DeepEquals(value, preset?["style"]?[field]))
                    {
                        edits.Remove(field);
                    }
                    else
                    {
                        edits[field] = value?.DeepClone();
                    }
                }
                formatPage.Dismiss();
            });
            formatPage.Header.AddView(accept, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
            formatPage.Show(detail);
        }

        void UpdateSave() => save?.Enabled = !busy && !string.IsNullOrWhiteSpace(name.Text);

        async Task Apply(string operation, JsonObject request)
        {
            if (busy)
            {
                return;
            }
            SetBusy(detail, true);
            UpdateSave();
            format.Enabled = false;
            if (delete is not null)
            {
                delete.Enabled = false;
            }
            try
            {
                await MutateAsync(operation, request);
                detail.Dismiss();
            }
            catch (Exception error)
            {
                if (!disposed)
                {
                    status.Text = ui.L(error.GetBaseException().Message);
                    status.Visibility = ViewStates.Visible;
                }
            }
            finally
            {
                SetBusy(detail, false);
                UpdateSave();
                format.Enabled = true;
                if (delete is not null)
                {
                    delete.Enabled = true;
                }
                Render();
            }
        }
    }

    internal static void RequestDraftClose(WorkbenchUi ui, WorkbenchForm page, bool changed)
    {
        if (!changed)
        {
            page.Dismiss();
            return;
        }
        new global::Android.App.AlertDialog.Builder(ui.Activity).SetMessage(ui.L("放弃修改？"))!
            .SetPositiveButton(ui.L("放弃修改"), (_, _) => page.Dismiss())!
            .SetNegativeButton(ui.L("取消"), (_, _) => { })!.Show();
    }
}
