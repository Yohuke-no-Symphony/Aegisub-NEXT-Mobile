using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleRowsAdapter(WorkbenchUi ui, JsonObject[] cues, HashSet<string> selected, string? current) : BaseAdapter<JsonObject>
{
    public override int Count => cues.Length;
    public override JsonObject this[int position] => cues[position];
    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var cue = cues[position];
        var label = convertView as TextView ?? ui.Label("", 14);
        label.SetMinimumHeight(ui.Unit(54));
        var chosen = selected.Contains(cue.Text("id")) || current == cue.Text("id");
        label.SetBackgroundColor(chosen ? ui.Inset : ui.Panel);
        label.SetTextColor(chosen ? ui.Accent : ui.Foreground);
        label.Text = WorkbenchData.Clock(cue["start"].Seconds()) + " – " + WorkbenchData.Clock(cue["end"].Seconds()) + "\n" + cue.Text("text");
        return label;
    }
}
