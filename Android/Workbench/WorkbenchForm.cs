using Android.App;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchForm
{
    private readonly WorkbenchUi ui;
    private readonly Dialog dialog;
    private readonly LinearLayout contents;
    private readonly bool isCloseAction;
    internal LinearLayout Rows { get; }
    internal TextView CloseButton { get; }
    internal FrameLayout Header { get; }
    internal event Action? Closed;
    internal Android.Graphics.Color Card => WorkbenchDesign.Color("formCard", ui.Dark);
    internal Android.Graphics.Color Foreground => WorkbenchDesign.Color("formForeground", ui.Dark);
    internal Android.Graphics.Color Label => WorkbenchDesign.Color("formLabel", ui.Dark);

    private float TextSize => WorkbenchDesign.Metric("formTextSize");
    private int Metric(string key) => ui.Unit(WorkbenchDesign.Metric(key));

    internal WorkbenchForm(WorkbenchUi ui, string title, string? key = null, string close = "关闭", Action? onClose = null,
        bool scroll = true)
    {
        this.ui = ui;
        isCloseAction = close == "关闭";
        dialog = new Dialog(ui.Activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        contents = ui.Stack();
        contents.ClipToOutline = true;
        Header = new FrameLayout(ui.Activity);
        UsePlainBackground(false);
        var heading = ui.Label(ui.L(title), TextSize, true);
        heading.SetTextColor(Foreground);
        heading.SetSingleLine(true);
        heading.Gravity = GravityFlags.Center;
        Header.AddView(heading, new FrameLayout.LayoutParams(-1, -1) { LeftMargin = ui.Unit(86), RightMargin = ui.Unit(86) });
        CloseButton = ui.Button(close, onClose ?? Dismiss);
        CloseButton.TextSize = TextSize;
        CloseButton.SetTextColor(ui.Accent);
        CloseButton.Background = ui.Background(WorkbenchUi.WithOpacity(Card, .75f), 18);
        CloseButton.SetPadding(ui.Unit(8), 0, ui.Unit(8), 0);
        Header.AddView(CloseButton, new FrameLayout.LayoutParams(-2, Metric("sheetCloseHeight"), GravityFlags.Start | GravityFlags.CenterVertical)
        {
            LeftMargin = Metric("sheetCloseInset")
        });
        contents.AddView(Header, -1, Metric("sheetHeaderHeight"));
        Rows = ui.Stack();
        Rows.SetPadding(Metric("formHorizontalInset"), Metric("formTopInset"), Metric("formHorizontalInset"), ui.Unit(16));
        contents.AddView(scroll ? ui.Scroll(Rows) : Rows, WorkbenchUi.Grow());
        if (key is not null)
        {
            contents.ImportantForAccessibility = ImportantForAccessibility.Yes;
            ui.Identify(contents, key + "_sheet");
            ui.Identify(CloseButton, key + "_close");
        }
        dialog.SetContentView(contents);
        dialog.DismissEvent += (_, _) => Closed?.Invoke();
    }

    internal void UsePlainBackground(bool plain)
    {
        var canvas = plain ? Card : WorkbenchDesign.Color("formCanvas", ui.Dark);
        contents.Background = ui.Background(canvas, WorkbenchDesign.Metric("sheetCornerRadius"));
        Header.SetBackgroundColor(canvas);
    }

    internal LinearLayout Section(string? title = null)
    {
        if (title is { Length: > 0 })
        {
            var label = ui.Label(ui.L(title), TextSize, true);
            label.SetTextColor(Label);
            label.SetPadding(Metric("formHorizontalInset"), 0, 0, ui.Unit(8));
            Rows.AddView(label);
        }
        var body = ui.Stack();
        body.Background = ui.Background(Card, WorkbenchDesign.Metric("formCardRadius"));
        body.ClipToOutline = true;
        Rows.AddView(body, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Metric("formSectionSpacing") });
        return body;
    }

    internal void AddRow(LinearLayout parent, View view)
    {
        if (parent.ChildCount > 0)
        {
            var divider = new View(ui.Activity);
            divider.SetBackgroundColor(WorkbenchDesign.Color("formSeparator", ui.Dark));
            parent.AddView(divider, new LinearLayout.LayoutParams(-1, 1)
            {
                LeftMargin = Metric("formHorizontalInset"), RightMargin = Metric("formHorizontalInset")
            });
        }
        view.SetMinimumHeight(Math.Max(view.MinimumHeight, Metric("formRowHeight")));
        parent.AddView(view, -1, -2);
    }

    internal TextView ActionRow(string label, Action action)
    {
        var button = ui.Button(label, action);
        button.TextSize = TextSize;
        button.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        button.SetTextColor(ui.Accent);
        button.SetPadding(Metric("formHorizontalInset"), ui.Unit(5), Metric("formHorizontalInset"), ui.Unit(5));
        return button;
    }

    internal View LabeledAction(string label, Action action, string icon, bool navigation = false)
    {
        var row = ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Metric("formHorizontalInset"), 0, Metric("formHorizontalInset"), 0);
        var tint = navigation ? Label : ui.Accent;
        var image = ui.Icon(icon, tint, navigation ? 16 : 22);
        var caption = ui.Label(ui.L(label), TextSize);
        caption.SetTextColor(navigation ? Foreground : ui.Accent);
        caption.SetPadding(0, 0, 0, 0);
        caption.ImportantForAccessibility = ImportantForAccessibility.No;
        if (navigation)
        {
            row.AddView(caption, new LinearLayout.LayoutParams(0, -2, 1));
            row.AddView(image, ui.Unit(16), ui.Unit(22));
        }
        else
        {
            row.AddView(image, new LinearLayout.LayoutParams(ui.Unit(24), ui.Unit(24)) { RightMargin = ui.Unit(16) });
            row.AddView(caption, new LinearLayout.LayoutParams(0, -2, 1));
        }
        row.Focusable = true;
        row.ContentDescription = ui.L(label);
        row.Click += (_, _) => ui.Run(action);
        return row;
    }

    internal void Show()
    {
        dialog.Show();
        var window = dialog.Window!;
        var bounds = ui.Activity.Window!.DecorView;
        window.SetBackgroundDrawable(new ColorDrawable(Android.Graphics.Color.Transparent));
        window.SetDimAmount(.2f);
        window.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateAlwaysHidden);
        bounds.LayoutChange += Resize;
        dialog.DismissEvent += (_, _) => bounds.LayoutChange -= Resize;
        Layout();

        void Resize(object? sender, View.LayoutChangeEventArgs args) => Layout();

        void Layout()
        {
            var width = bounds.Width > 0 ? bounds.Width : ui.Activity.Resources!.DisplayMetrics!.WidthPixels;
            var height = bounds.Height > 0 ? bounds.Height : ui.Activity.Resources!.DisplayMetrics!.HeightPixels;
            var compact = ui.Activity.Resources!.Configuration!.SmallestScreenWidthDp < 600 ||
                width < Metric("compactWidth") || height < Metric("compactHeight");
            var topAndBottom = Metric("phoneSheetTop");
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && bounds.RootWindowInsets is { } insets)
            {
                var safe = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                topAndBottom = safe.Top + safe.Bottom;
            }
            var header = (LinearLayout.LayoutParams)Header.LayoutParameters!;
            header.Height = Metric(compact ? "sheetHeaderHeight" : "regularSheetHeaderHeight");
            Header.LayoutParameters = header;
            var close = (FrameLayout.LayoutParams)CloseButton.LayoutParameters!;
            close.LeftMargin = Metric(compact ? "sheetCloseInset" : "regularSheetCloseInset");
            CloseButton.LayoutParameters = close;
            var closeWidth = isCloseAction && !ui.IsChinese ? "regularSheetCloseEnglishMinimumWidth" : "regularSheetCloseMinimumWidth";
            CloseButton.SetMinimumWidth(compact ? ui.Unit(42) : Metric(closeWidth));
            window.SetGravity(compact ? GravityFlags.Bottom | GravityFlags.CenterHorizontal : GravityFlags.Center);
            window.SetLayout(compact ? width : Math.Min(width - ui.Unit(36), Metric("regularSheetWidth")),
                compact ? Math.Max(ui.Unit(120), height - topAndBottom) : Math.Min(height - ui.Unit(36), Metric("regularSheetHeight")));
        }
    }

    internal void Dismiss() => dialog.Dismiss();

    internal void SetCancelable(bool enabled) => dialog.SetCancelable(enabled);

    internal void CaptureKeys(Func<KeyEvent, bool> handle)
    {
        dialog.KeyPress += (_, args) =>
        {
            if (args.Event is { } key)
            {
                args.Handled = handle(key);
            }
        };
    }
}
