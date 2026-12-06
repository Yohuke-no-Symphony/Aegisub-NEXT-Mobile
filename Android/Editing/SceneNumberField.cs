using System.Globalization;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal static class SceneNumberField
{
    internal static string Format(double value) => value.ToString("0.########", CultureInfo.CurrentCulture);

    internal static EditText Create(WorkbenchUi ui, string title, double value, int id)
    {
        var field = new EditText(ui.Activity)
        {
            Id = id,
            Text = Format(value),
            TextSize = 12,
            ContentDescription = title,
            Typeface = Typeface.Monospace,
            ImeOptions = ImeAction.Done,
            Gravity = GravityFlags.CenterVertical
        };
        field.SetSingleLine(true);
        field.InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned;
        field.SetTextColor(ui.Foreground);
        field.SetSelectAllOnFocus(true);
        field.SetPadding(ui.Unit(7), 0, ui.Unit(7), 0);
        field.Background = ui.Background(ui.Inset, 6, true);
        return field;
    }

    internal static bool TryRead(EditText field, double original, out double value)
    {
        if (field.Text == Format(original))
        {
            value = original;
            return true;
        }
        const NumberStyles STYLE = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        var text = field.Text?.Trim();
        return (double.TryParse(text, STYLE, CultureInfo.CurrentCulture, out value) ||
            double.TryParse(text, STYLE, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);
    }

    internal static void Finish(WorkbenchUi ui, View field)
    {
        if (ui.Activity.GetSystemService(global::Android.Content.Context.InputMethodService) is InputMethodManager keyboard)
        {
            keyboard.HideSoftInputFromWindow(field.WindowToken, HideSoftInputFlags.None);
        }
        field.ClearFocus();
    }
}
