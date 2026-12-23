using AegiNext.Export.Presets;
using Android.App;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class EffectLibraryPanel
{
    private void AddVideoPresets()
    {
        AddAction(body, "新建压制预设", () => EditVideoPreset(null), Resource.Id.library_new_videoPreset);
        if (busy && library.Count == 0)
        {
            AddLoadingRows();
            return;
        }
        var compatible = ui.Host.VideoPresets(library).OfType<JsonObject>()
            .ToDictionary(row => row.Text("id"), StringComparer.OrdinalIgnoreCase);
        foreach (var item in library.Rows("exportPresets"))
        {
            var id = item.Text("id");
            var name = item.Text("name");
            compatible.TryGetValue(id, out var preset);
            var row = ui.Stack(true);
            row.SetGravity(GravityFlags.CenterVertical);
            row.Background = ui.Background(ui.Panel, Radius);
            var edit = ui.Button(name, () => EditVideoPreset(preset));
            edit.Text = edit.ContentDescription = name;
            edit.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
            edit.Enabled = !busy && preset != null;
            row.AddView(edit, WorkbenchUi.Grow(true));
            if (preset == null)
            {
                var label = ui.Label(ui.L("仅桌面端"), 12);
                label.SetTextColor(ui.Secondary);
                row.AddView(label, -2, -2);
            }
            var remove = ui.IconButton("删除", "trash", () =>
            {
                new AlertDialog.Builder(ui.Activity).SetTitle(ui.L("删除压制预设"))!.SetMessage(name)!
                    .SetPositiveButton(ui.L("删除"), (_, _) => ui.Run(() => UpdateVideoPreset(id, null)))!
                    .SetNegativeButton(ui.L("取消"), (_, _) => { })!.Show();
            }, WorkbenchDesign.Color("destructive", ui.Dark));
            remove.Enabled = !busy;
            remove.ContentDescription = $"{ui.L("删除")} {name}";
            row.AddView(remove, ui.Unit(44), ui.Unit(44));
            body.AddView(row, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        }
    }

    private void EditVideoPreset(JsonObject? preset)
    {
        var id = preset.Text("id", Guid.NewGuid().ToString());
        var editor = new WorkbenchForm(ui, "压制预设", close: "取消");
        editor.CloseButton.Id = Resource.Id.library_back;
        var fields = editor.Section();
        var name = new EditText(ui.Activity) { Id = Resource.Id.library_name, Text = preset.Text("name"), Hint = ui.L("名称") };
        name.SetTextColor(ui.Foreground);
        name.SetSingleLine();
        name.ImeOptions = ImeAction.Done | (ImeAction)(ImeFlags.NoExtractUi | ImeFlags.NoFullscreen);
        editor.AddRow(fields, name);
        var options = new BurnInOptionsForm(ui, editor, fields);
        options.Load(preset);
        var mute = new Switch(ui.Activity) { Text = ui.L("移除音频"), Checked = preset.Flag("muteAudio") };
        mute.SetTextColor(ui.Foreground);
        editor.AddRow(fields, mute);
        string CleanName() => (name.Text ?? "").Trim().Normalize();
        var save = ui.Button("保存", () =>
        {
            if (options.Read() is not { } row)
            {
                return;
            }
            row["id"] = id;
            row["name"] = CleanName();
            row["muteAudio"] = mute.Checked;
            UpdateVideoPreset(id, row);
            editor.Dismiss();
        });
        save.Id = Resource.Id.library_save;
        void Update()
        {
            var label = CleanName();
            save.Enabled = label.Length is > 0 and <= VideoExportPresetValidator.MAX_NAME_LENGTH && options.Read() is not null &&
                !library.Rows("exportPresets").Any(row => row.Text("id") != id &&
                    string.Equals(row.Text("name"), label, StringComparison.OrdinalIgnoreCase));
        }
        name.TextChanged += (_, _) => Update();
        options.Changed += Update;
        editor.Header.AddView(save, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        Update();
        editor.Show(form);
    }

    private void UpdateVideoPreset(string id, JsonObject? row)
    {
        ui.Host.UpdateVideoPreset(id, row);
        Publish(ui.Host.Query(new() { ["kind"] = "effectLibrary" }));
    }
}
