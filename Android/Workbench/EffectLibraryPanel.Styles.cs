using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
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
        var detail = Detail(preset is null ? "新建样式" : "编辑样式", scroll: false);
        detail.Rows.FocusableInTouchMode = true;
        var preview = new SubtitleStyleDraftPreview(ui, detail.Rows, directory, preset?.Text("id"));
        detail.Closed += preview.Dispose;
        var content = ui.Stack();
        var families = (library["fontFamilies"] as JsonArray)?.Select(value => value?.ToString() ?? "");
        var fields = new SubtitleStyleFields(ui, preset?["style"], new(), families);
        var name = new EditText(ui.Activity)
        {
            Id = Resource.Id.library_name,
            Text = preset.Text("name"),
            Hint = ui.L("样式名称"),
            ContentDescription = ui.L("样式名称"),
            InputType = InputTypes.ClassText
        };
        name.SetSingleLine();
        name.ImeOptions = ImeAction.Done | (ImeAction)(ImeFlags.NoExtractUi | ImeFlags.NoFullscreen);
        name.SetTextColor(ui.Foreground);
        TextView? save = null;
        save = ui.Button("保存", Save);
        save.Id = Resource.Id.library_save;
        detail.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        content.AddView(name, new LinearLayout.LayoutParams(-1, ui.Unit(44)) { BottomMargin = Spacing });
        var heading = ui.Label(ui.L("文字格式"), 16, true);
        heading.Id = Resource.Id.library_style_format;
        heading.AccessibilityHeading = true;
        heading.SetPadding(0, 0, 0, 0);
        content.AddView(heading, -1, -2);
        fields.AddTo(content);
        fields.Changed += UpdatePreview;
        if (preset is not null)
        {
            var delete = ui.Button("删除样式", () => ui.Confirm("移除个人样式？", () => _ = Apply("deleteLibraryPreset",
                new() { ["presetId"] = preset.Text("id"), ["itemKind"] = "style" })));
            content.AddView(delete, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Spacing });
        }
        detail.Rows.AddView(ui.Scroll(content), WorkbenchUi.Grow());
        name.TextChanged += (_, _) => UpdateSave();
        UpdateSave();
        detail.CaptureClose(() => RequestDraftClose(ui, detail, HasChanges()));
        detail.Rows.RequestFocus();
        detail.Show(form);
        UpdatePreview();

        void UpdatePreview() => preview.Update(CaptureValidPatch());

        JsonObject? CaptureValidPatch()
        {
            try
            {
                return fields.CaptureChanges(onlyChanged: true);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        bool HasChanges()
        {
            if ((name.Text?.Trim() ?? "") != preset.Text("name"))
            {
                return true;
            }
            return CaptureValidPatch() is not { Count: 0 };
        }

        void UpdateSave()
        {
            if (save is not null)
            {
                save.Enabled = !busy && !string.IsNullOrWhiteSpace(name.Text);
            }
        }

        void Save()
        {
            var request = new JsonObject
            {
                ["name"] = name.Text?.Trim(),
                ["style"] = fields.CaptureChanges(onlyChanged: true),
                ["presetId"] = preset?.Text("id")
            };
            _ = Apply("saveLibraryStyle", request);
        }

        async Task Apply(string operation, JsonObject request)
        {
            if (busy)
            {
                return;
            }
            SetBusy(detail, true);
            UpdateSave();
            detail.Rows.RequestFocus();
            SetEditingEnabled(content, false);
            try
            {
                await MutateAsync(operation, request);
                detail.Dismiss();
            }
            catch (Exception error)
            {
                if (!disposed)
                {
                    ui.Error(error.GetBaseException().Message);
                }
            }
            finally
            {
                SetBusy(detail, false);
                UpdateSave();
                SetEditingEnabled(content, true);
                Render();
            }
        }

        static void SetEditingEnabled(View view, bool enabled)
        {
            view.Enabled = enabled;
            if (view is ViewGroup group)
            {
                for (var index = 0; index < group.ChildCount; index++)
                {
                    SetEditingEnabled(group.GetChildAt(index)!, enabled);
                }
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
