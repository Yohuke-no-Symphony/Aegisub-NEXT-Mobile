using Android.Text;
using Android.Views;
using Android.Widget;
using Android.Window;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchSelectionMenu(WorkbenchUi ui, IEnumerable<WorkbenchMenuItem> options) : BaseAdapter
{
    private readonly WorkbenchMenuState state = new(options);
    private readonly int rowHeight = Math.Max(ui.Unit(44), ui.Label("", 16).LineHeight + ui.Unit(10));

    public override int Count => state.Items.Length;
    public override Java.Lang.Object GetItem(int position) => new Java.Lang.String(state.Items[position].Label);
    public override long GetItemId(int position) => position;
    public override bool AreAllItemsEnabled() => false;
    public override bool IsEnabled(int position) => state.Items[position].Enabled;

    internal void Show(View anchor, (float X, float Y)? point = null)
    {
        if (Count == 0 || !anchor.IsAttachedToWindow)
        {
            return;
        }
        var content = ui.Identify(ui.Stack(), "workbench_popup_menu");
        content.ImportantForAccessibility = ImportantForAccessibility.Yes;
        content.SetPadding(ui.Unit(5), ui.Unit(5), ui.Unit(5), ui.Unit(5));
        var list = new ListView(ui.Activity)
        {
            Adapter = this,
            DividerHeight = 0,
            VerticalScrollBarEnabled = true,
            CacheColorHint = Android.Graphics.Color.Transparent
        };
        var popup = new WorkbenchPopup(ui, anchor, content, point);
        var back = ui.Identify(ui.Label(ui.L("返回")), "workbench_popup_back");
        back.Focusable = true;
        back.Click += (_, _) => ui.Run(Back);
        back.SetTextColor(ui.Accent);
        back.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        back.SetSingleLine();
        back.Ellipsize = TextUtils.TruncateAt.End;
        back.Visibility = ViewStates.Gone;
        content.AddView(back, -1, rowHeight);
        content.AddView(list, WorkbenchUi.Grow());
        var callback = new WorkbenchBackCallback(Back);
        IOnBackInvokedDispatcher? dispatcher = null;
        content.ViewAttachedToWindow += (_, _) =>
        {
            dispatcher = content.FindOnBackInvokedDispatcher();
            dispatcher?.RegisterOnBackInvokedCallback(IOnBackInvokedDispatcher.PriorityOverlay, callback);
        };
        list.ItemClick += (_, e) => ui.Run(() =>
        {
            var previous = state.Items;
            var selected = state.Activate(e.Position);
            if (selected != null)
            {
                popup.Dismiss();
                selected();
            }
            else if (state.Items != previous)
            {
                Refresh();
            }
        });
        list.KeyPress += HandleKey;
        back.KeyPress += HandleKey;
        popup.Show(ui.Unit(284), Height(), () =>
        {
            state.Close();
            dispatcher?.UnregisterOnBackInvokedCallback(callback);
            callback.Dispose();
        });
        list.SetSelection(state.FocusIndex);

        int Height() => checked((Count + (state.ParentLabel == null ? 0 : 1)) * rowHeight + ui.Unit(10));

        void HandleKey(object? sender, View.KeyEventArgs args)
        {
            if (args.KeyCode is Keycode.Back or Keycode.Escape or Keycode.DpadLeft)
            {
                args.Handled = true;
                if (args.Event?.Action == KeyEventActions.Up)
                {
                    Back();
                }
            }
        }

        void Back()
        {
            state.Back();
            if (state.Closed)
            {
                popup.Dismiss();
                return;
            }
            Refresh();
        }

        void Refresh()
        {
            back.Visibility = state.ParentLabel != null ? ViewStates.Visible : ViewStates.Gone;
            back.Text = "‹  " + ui.L(state.ParentLabel ?? "");
            back.ContentDescription = ui.L("返回") + " · " + ui.L(state.ParentLabel ?? "");
            NotifyDataSetChanged();
            popup.Resize(ui.Unit(284), Height());
            list.RequestFocus();
            list.SetSelection(state.FocusIndex);
        }
    }

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var item = state.Items[position];
        var label = ui.L(item.Label);
        var row = ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(ui.Unit(7), 0, ui.Unit(7), 0);
        row.LayoutParameters = new AbsListView.LayoutParams(-1, -2);
        row.SetMinimumHeight(rowHeight);
        row.Selected = item.Selected;
        row.Enabled = item.Enabled;
        row.Alpha = item.Enabled ? 1f : WorkbenchDesign.Metric("toolbarButtonDisabledOpacity");
        row.ContentDescription = label;
        row.ImportantForAccessibility = ImportantForAccessibility.Yes;
        if (item.ResourceName != null)
        {
            ui.Identify(row, item.ResourceName);
        }
        var color = item.Destructive ? WorkbenchDesign.Color("destructive", ui.Dark) : ui.Foreground;
        var icon = item.Selected ? "check" : item.Icon;
        if (icon != null)
        {
            row.AddView(ui.Icon(icon, item.Selected ? ui.Accent : color, 17), ui.Unit(22), ui.Unit(24));
        }
        else
        {
            row.AddView(new Space(ui.Activity), ui.Unit(22), ui.Unit(24));
        }
        var title = ui.Label(label, 16);
        title.SetTextColor(color);
        title.SetMaxLines(2);
        title.Ellipsize = TextUtils.TruncateAt.End;
        title.ImportantForAccessibility = ImportantForAccessibility.No;
        row.AddView(title, new LinearLayout.LayoutParams(0, -2, 1));
        if (item.Children != null)
        {
            row.AddView(ui.Icon("chevronForward", ui.Secondary, 14), ui.Unit(18), ui.Unit(22));
        }
        if (!item.StartsSection || position == 0)
        {
            return row;
        }
        var group = ui.Stack();
        group.AddView(ui.Separator(), -1, 1);
        group.AddView(row, -1, -2);
        return group;
    }
}
