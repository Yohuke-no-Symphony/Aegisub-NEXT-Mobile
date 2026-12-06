using System.Globalization;
using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneMaskNodeAdapter(WorkbenchUi ui, JsonObject[] nodes, string? selected) : BaseAdapter<JsonObject>
{
    public override int Count => nodes.Length;
    public override JsonObject this[int position] => nodes[position];
    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var row = convertView as LinearLayout;
        if (row is null)
        {
            row = ui.Stack(true);
            row.Id = Resource.Id.scene_mask_node;
            row.LayoutParameters = new AbsListView.LayoutParams(-1, ui.Unit(34));
            row.AddView(ui.Label("", 12), WorkbenchUi.Grow(true));
            var coordinate = ui.Label("", 12);
            coordinate.Typeface = Typeface.Monospace;
            coordinate.SetTextColor(ui.Secondary);
            row.AddView(coordinate, -2, -1);
        }
        var node = nodes[position];
        row.Selected = node.Text("id") == selected;
        row.Background = row.Selected ? ui.Background(WorkbenchUi.WithOpacity(ui.Accent, .18f), 4) : null;
        ((TextView)row.GetChildAt(0)!).Text = $"{ui.L("节点")} {position + 1}";
        var point = node["position"];
        ((TextView)row.GetChildAt(1)!).Text = string.Format(CultureInfo.CurrentCulture,
            "{0:0.##}, {1:0.##}", point.Number("x"), point.Number("y"));
        return row;
    }
}
