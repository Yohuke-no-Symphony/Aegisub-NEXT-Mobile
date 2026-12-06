using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchSelectionMenu(WorkbenchUi ui, IReadOnlyList<(string Label, bool Selected, Action Choose)> options)
    : BaseAdapter
{
    public override int Count => options.Count;
    public override Java.Lang.Object GetItem(int position) => new Java.Lang.String(options[position].Label);
    public override long GetItemId(int position) => position;

    internal void Show(View anchor)
    {
        if (Count == 0 || !anchor.IsAttachedToWindow)
        {
            return;
        }
        using var frame = new Android.Graphics.Rect();
        anchor.GetWindowVisibleDisplayFrame(frame);
        var location = new int[2];
        anchor.GetLocationOnScreen(location);
        var inset = ui.Unit(12);
        var rowHeight = ui.Unit(42);
        var width = Math.Min(ui.Unit(250), Math.Max(1, frame.Width() - 2 * inset));
        var height = Math.Min(Count * rowHeight + ui.Unit(12), Math.Max(rowHeight, frame.Height() - 2 * inset));
        var minX = frame.Left + inset;
        var minY = frame.Top + inset;
        var x = Math.Clamp(location[0] + (anchor.Width - width) / 2, minX, Math.Max(minX, frame.Right - width - inset));
        var y = Math.Clamp(location[1] - height - ui.Unit(6), minY, Math.Max(minY, frame.Bottom - height - inset));
        var list = new ListView(ui.Activity)
        {
            Adapter = this,
            DividerHeight = 0,
            VerticalScrollBarEnabled = true,
            ClipToOutline = true
        };
        list.SetPadding(ui.Unit(6), ui.Unit(6), ui.Unit(6), ui.Unit(6));
        var background = ui.Background(ui.Inset, 26, true);
        list.Background = background;
        var popup = new PopupWindow(list, width, height, true)
        {
            OutsideTouchable = true,
            Elevation = ui.Unit(12),
            InputMethodMode = Android.Widget.InputMethod.NotNeeded
        };
        popup.SetBackgroundDrawable(background.GetConstantState()?.NewDrawable());
        list.ItemClick += (_, e) =>
        {
            popup.Dismiss();
            ui.Run(options[e.Position].Choose);
        };
        popup.ShowAtLocation(anchor, GravityFlags.Top | GravityFlags.Left, x, y);
        var selected = options.Select((option, index) => (option.Selected, Index: index))
            .FirstOrDefault(option => option.Selected).Index;
        if (selected >= height / rowHeight)
        {
            list.SetSelection(selected);
        }
    }

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var (label, selected, _) = options[position];
        var row = ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(ui.Unit(7), 0, ui.Unit(7), 0);
        row.LayoutParameters = new AbsListView.LayoutParams(-1, ui.Unit(42));
        row.Selected = selected;
        var marker = new FrameLayout(ui.Activity);
        if (selected)
        {
            marker.AddView(ui.Icon("check", ui.Foreground, 16),
                new FrameLayout.LayoutParams(ui.Unit(20), ui.Unit(20), GravityFlags.Center));
        }
        row.AddView(marker, ui.Unit(26), -1);
        var title = ui.Label(label, 16);
        title.SetSingleLine(true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        row.AddView(title, WorkbenchUi.Grow(true));
        return row;
    }
}
