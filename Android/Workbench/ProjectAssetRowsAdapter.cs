using System.Globalization;
using System.Text.Json.Nodes;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ProjectAssetRowsAdapter(WorkbenchUi ui, bool icons, int columns, int thumbnailSize,
    IReadOnlyList<(string Name, JsonObject? Item, JsonObject Image)> entries,
    IReadOnlyList<(string Name, JsonObject? Item, JsonObject Image)> references,
    Action<View, JsonObject?, JsonObject> showMenu) : BaseAdapter<int>
{
    private int EntryRows => (entries.Count + columns - 1) / columns;
    public override int Count => EntryRows + (references.Count == 0 ? 0 : 1 + (references.Count + columns - 1) / columns);
    public override int this[int position] => position;
    public override long GetItemId(int position) => position;
    public override bool AreAllItemsEnabled() => false;
    public override bool IsEnabled(int position) => position != EntryRows;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        if (position == EntryRows)
        {
            var heading = ui.Label(ui.L("工程引用的图片"), 12);
            heading.SetTextColor(ui.Secondary);
            heading.SetPadding(0, ui.Unit(5), 0, ui.Unit(2));
            heading.AccessibilityHeading = true;
            return heading;
        }

        var row = ui.Stack(true);
        var range = position < EntryRows ? entries : references;
        var start = position < EntryRows ? position * columns : (position - EntryRows - 1) * columns;
        for (var column = 0; column < columns; column++)
        {
            var index = start + column;
            var cell = index < range.Count ? Cell(range[index]) : new View(ui.Activity);
            row.AddView(cell, new LinearLayout.LayoutParams(0, -2, 1) { RightMargin = column == columns - 1 ? 0 : ui.Unit(8) });
        }
        row.SetPadding(0, 0, 0, icons ? ui.Unit(8) : 0);
        return row;
    }

    private View Cell((string Name, JsonObject? Item, JsonObject Image) entry)
    {
        var linked = entry.Image.Flag("linked");
        var link = ui.Icon("relink", ui.Secondary, 12);
        var warning = WorkbenchDesign.Color("warning", ui.Dark);
        var status = ui.Label("", 10);
        status.SetTextColor(warning);
        status.SetPadding(0, 0, 0, 0);
        status.Gravity = GravityFlags.Center;
        status.Visibility = ViewStates.Gone;
        link.Visibility = linked ? ViewStates.Visible : ViewStates.Gone;
        var count = entry.Image.Number("uses").ToString("0", CultureInfo.CurrentCulture);
        var uses = ui.L("使用 %lld 次").Replace("%lld", count, StringComparison.Ordinal);
        var tile = ui.Stack(!icons);
        tile.Id = Resource.Id.assets_entry;
        tile.Focusable = true;
        tile.ImportantForAccessibility = ImportantForAccessibility.Yes;
        tile.DescendantFocusability = DescendantFocusability.BlockDescendants;
        tile.SetGravity(icons ? GravityFlags.CenterHorizontal : GravityFlags.CenterVertical);
        tile.SetMinimumHeight(ui.Unit(34));
        tile.Click += (_, _) => ui.Run(() => showMenu(tile, entry.Item, entry.Image));
        tile.LongClick += (_, args) =>
        {
            args.Handled = true;
            ui.Run(() => showMenu(tile, entry.Item, entry.Image));
        };

        void UpdateStatus(bool? available)
        {
            var description = available == false ? ui.L(linked ? "需要重新授权" : "素材文件不可用") : linked ? ui.L("链接原文件") : "";
            tile.ContentDescription = string.Join(", ", new[] { entry.Name, description, icons ? "" : uses }
                .Where(value => value.Length > 0));
            link.Visibility = linked && available != false ? ViewStates.Visible : ViewStates.Gone;
            status.Text = description;
            status.Visibility = available == false && icons ? ViewStates.Visible : ViewStates.Gone;
        }

        var size = ui.Unit(icons ? thumbnailSize : Math.Clamp(thumbnailSize / 4, 16, 24));
        var preview = new AssetThumbnail(ui, entry.Image.Text("id"), size, entry.Name, available => UpdateStatus(available))
        {
            ImportantForAccessibility = ImportantForAccessibility.No
        };
        tile.AddView(preview, size, size);
        var label = ui.Label(entry.Name, 13);
        label.SetSingleLine();
        label.Ellipsize = TextUtils.TruncateAt.Middle;
        label.SetPadding(icons ? 0 : ui.Unit(6), 0, 0, 0);
        label.Gravity = icons ? GravityFlags.Center : GravityFlags.CenterVertical;
        label.ImportantForAccessibility = ImportantForAccessibility.No;
        tile.AddView(label, icons ? new LinearLayout.LayoutParams(-1, -2) : new LinearLayout.LayoutParams(0, -2, 1));
        tile.AddView(link, ui.Unit(17), ui.Unit(16));
        if (icons)
        {
            status.ImportantForAccessibility = ImportantForAccessibility.No;
            tile.AddView(status, -1, -2);
        }
        else
        {
            var usage = ui.Label(uses, 11);
            usage.SetTextColor(ui.Secondary);
            usage.SetPadding(ui.Unit(4), 0, 0, 0);
            usage.ImportantForAccessibility = ImportantForAccessibility.No;
            tile.AddView(usage, -2, -2);
        }
        UpdateStatus(null);
        return tile;
    }
}
