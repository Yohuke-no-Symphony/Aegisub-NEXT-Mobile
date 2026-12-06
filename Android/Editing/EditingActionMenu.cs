using Android.App;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EditingActionMenu : ArrayAdapter<string>
{
    private readonly (string Label, Action? Select)[] actions;

    private EditingActionMenu(WorkbenchUi ui, (string Label, Action? Select)[] actions)
        : base(ui.Activity, Android.Resource.Layout.SimpleListItem1, actions.Select(item => ui.L(item.Label)).ToArray())
    {
        this.actions = actions;
    }

    internal static void Show(WorkbenchUi ui, string title, IEnumerable<(string Label, Action? Select)> actions)
    {
        var rows = actions.ToArray();
        var adapter = new EditingActionMenu(ui, rows);
        new AlertDialog.Builder(ui.Activity)
            .SetTitle(ui.L(title))!
            .SetAdapter(adapter, (_, e) =>
            {
                if (rows[e.Which].Select is { } select)
                {
                    ui.Run(select);
                }
            })!
            .SetNegativeButton(ui.L("取消"), (_, _) => { })!
            .Show();
    }

    public override bool AreAllItemsEnabled() => false;

    public override bool IsEnabled(int position) => actions[position].Select is not null;

    public override View GetView(int position, View? convertView, ViewGroup parent)
    {
        var view = base.GetView(position, convertView, parent);
        view.Enabled = IsEnabled(position);
        view.Alpha = view.Enabled ? 1f : .45f;
        return view;
    }
}
