using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class FormChoiceAdapter(WorkbenchUi ui, string[] titles)
    : ArrayAdapter<string>(ui.Activity, global::Android.Resource.Layout.SimpleSpinnerItem, titles)
{
    public override View GetView(int position, View? convertView, ViewGroup parent)
    {
        var item = (TextView)base.GetView(position, convertView, parent);
        item.TextSize = WorkbenchDesign.Metric("formTextSize");
        item.SetTextColor(ui.Accent);
        item.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
        item.SetPadding(0, 0, 0, 0);
        return item;
    }
}
