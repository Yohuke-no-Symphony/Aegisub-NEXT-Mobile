using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchForm
{
    private readonly WorkbenchUi ui;
    private readonly LinearLayout contents;
    private readonly bool isCloseAction;
    private readonly bool fullScreen;
    private readonly View? backIcon;
    private readonly string? resourceKey;
    private Dialog? dialog;
    private WorkbenchForm? parent;
    private WorkbenchForm? child;
    private Func<KeyEvent, bool>? keyHandler;
    private Action? closeRequested;
    private bool cancelable = true;
    private bool compactBackground;
    private bool fullScreenLandscape;
    private Color backgroundColor;
    private readonly string title;

    private WorkbenchForm Root => parent?.Root ?? this;
    private WorkbenchForm Current => child?.Current ?? this;
    internal string VisibleTitle => Current.title;
    internal LinearLayout Rows { get; }
    internal TextView CloseButton { get; }
    internal FrameLayout Header { get; }
    internal event Action? Closed;
    internal Android.Graphics.Color Card => WorkbenchDesign.Color("formCard", ui.Dark);
    internal Android.Graphics.Color Foreground => WorkbenchDesign.Color("formForeground", ui.Dark);
    internal Android.Graphics.Color Label => WorkbenchDesign.Color("formLabel", ui.Dark);

    internal float TextSize => WorkbenchDesign.Metric("formTextSize");
    internal int HorizontalInset => Metric("formHorizontalInset");
    private int Metric(string key) => ui.Unit(WorkbenchDesign.Metric(key));

    internal void IdentifyContent(int id)
    {
        contents.Id = id;
        contents.ImportantForAccessibility = ImportantForAccessibility.Yes;
    }

    internal WorkbenchForm(WorkbenchUi ui, string title, string? key = null, string close = "关闭", Action? onClose = null,
        bool scroll = true, bool fullScreen = false)
    {
        this.ui = ui;
        this.title = title;
        this.fullScreen = fullScreen;
        closeRequested = onClose;
        resourceKey = key;
        isCloseAction = close == "关闭";
        contents = ui.Stack();
        contents.ClipToOutline = true;
        Header = new FrameLayout(ui.Activity);
        UsePlainBackground(false);
        var heading = ui.Label(ui.L(title), TextSize, true);
        heading.SetTextColor(Foreground);
        heading.SetSingleLine(true);
        heading.Gravity = GravityFlags.Center;
        Header.AddView(heading, new FrameLayout.LayoutParams(-1, -1) { LeftMargin = ui.Unit(86), RightMargin = ui.Unit(86) });
        CloseButton = ui.Button(close, RequestClose);
        CloseButton.TextSize = TextSize;
        CloseButton.SetTextColor(ui.Accent);
        CloseButton.Background = ui.Background(WorkbenchUi.WithOpacity(Card, .75f), 18);
        CloseButton.SetPadding(ui.Unit(8), 0, ui.Unit(8), 0);
        Header.AddView(CloseButton, new FrameLayout.LayoutParams(-2, Metric("sheetCloseHeight"), GravityFlags.Start | GravityFlags.CenterVertical)
        {
            LeftMargin = Metric("sheetCloseInset")
        });
        if (close == "返回")
        {
            CloseButton.Text = "";
            CloseButton.ContentDescription = ui.L(close);
            CloseButton.Background = ui.Background(WorkbenchUi.WithOpacity(Card, .75f), 22);
            backIcon = ui.Icon("chevronForward", Foreground, 22);
            backIcon.Rotation = 180;
            backIcon.ImportantForAccessibility = ImportantForAccessibility.No;
            Header.AddView(backIcon, new FrameLayout.LayoutParams(ui.Unit(22), ui.Unit(22), GravityFlags.Start | GravityFlags.CenterVertical));
        }
        contents.AddView(Header, -1, Metric("sheetHeaderHeight"));
        if (fullScreen)
        {
            Header.AddView(ui.Separator(), new FrameLayout.LayoutParams(-1, ui.Unit(1), GravityFlags.Bottom));
        }
        Rows = ui.Stack();
        Rows.SetPadding(Metric("formHorizontalInset"), Metric("formTopInset"), Metric("formHorizontalInset"), ui.Unit(16));
        contents.AddView(scroll ? ui.Scroll(Rows) : Rows, WorkbenchUi.Grow());
        if (key is not null)
        {
            contents.ImportantForAccessibility = ImportantForAccessibility.Yes;
            ui.Identify(contents, key + "_sheet");
            ui.Identify(CloseButton, key + "_close");
        }
    }

    internal void UsePlainBackground(bool plain)
    {
        backgroundColor = plain ? Card : fullScreen ? ui.Canvas : WorkbenchDesign.Color("formCanvas", ui.Dark);
        Header.SetBackgroundColor(fullScreen ? ui.Panel : backgroundColor);
        UpdateBackground();
    }

    private void UpdateBackground()
    {
        if (fullScreen || fullScreenLandscape)
        {
            contents.Background = new ColorDrawable(backgroundColor);
            return;
        }
        var radius = WorkbenchDesign.Metric("sheetCornerRadius");
        var background = ui.Background(backgroundColor, radius);
        if (compactBackground)
        {
            var corner = (float)ui.Unit(radius);
            background.SetCornerRadii([corner, corner, corner, corner, 0, 0, 0, 0]);
        }
        contents.Background = background;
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

    internal LinearLayout FieldRow()
    {
        var row = ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPaddingRelative(HorizontalInset, 0, HorizontalInset, 0);
        return row;
    }

    internal TextView FieldLabel(string text)
    {
        var label = ui.Label(text, TextSize);
        label.SetTextColor(Foreground);
        label.SetPadding(0, 0, 0, 0);
        return label;
    }

    internal TextView ActionRow(string label, Action action)
    {
        var button = ui.Button(label, action);
        button.TextSize = TextSize;
        button.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        button.SetTextColor(ui.Accent);
        button.SetPaddingRelative(HorizontalInset, ui.Unit(5), HorizontalInset, ui.Unit(5));
        return button;
    }

    internal View LabeledAction(string label, Action action, string icon, bool navigation = false)
    {
        var row = FieldRow();
        var tint = navigation ? Label : ui.Accent;
        var image = ui.Icon(icon, tint, navigation ? 16 : 22);
        var caption = FieldLabel(ui.L(label));
        caption.SetTextColor(navigation ? Foreground : ui.Accent);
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

    internal void Show(WorkbenchForm? from = null)
    {
        if (from is not null)
        {
            var root = from.Root;
            if (root.dialog is not { } sheet || root.Current != from)
            {
                return;
            }
            parent = from;
            from.child = this;
            if (!root.fullScreen && root.resourceKey is { } key)
            {
                contents.ImportantForAccessibility = ImportantForAccessibility.Yes;
                ui.Identify(contents, key + "_sheet");
                ui.Identify(CloseButton, key + "_back");
            }
            Present(sheet);
            return;
        }
        if (dialog is not null)
        {
            return;
        }
        var host = new Dialog(ui.Activity);
        dialog = host;
        host.RequestWindowFeature((int)WindowFeatures.NoTitle);
        host.SetContentView(contents);
        host.SetCancelable(cancelable);
        host.KeyPress += (_, args) =>
        {
            if (args.Event is not { } key)
            {
                return;
            }
            if (key.KeyCode == Keycode.Back && Current != this)
            {
                args.Handled = true;
                if (key.Action == KeyEventActions.Up && Current.cancelable)
                {
                    Current.HandleBack();
                }
            }
            else
            {
                args.Handled = Current.keyHandler?.Invoke(key) == true;
            }
        };
        host.Show();
        var window = host.Window!;
        var bounds = ui.Activity.Window!.DecorView;
        window.SetBackgroundDrawable(new ColorDrawable(Android.Graphics.Color.Transparent));
        window.SetDimAmount(.2f);
        window.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateAlwaysHidden);
        WorkbenchBackCallback? back = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            back = new(() =>
            {
                if (Current.cancelable)
                {
                    Current.HandleBack();
                }
            });
            host.OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, back);
        }
        bounds.LayoutChange += Resize;
        host.DismissEvent += (_, _) =>
        {
            bounds.LayoutChange -= Resize;
            if (OperatingSystem.IsAndroidVersionAtLeast(33) && back is not null)
            {
                host.OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(back);
                back.Dispose();
            }
            dialog = null;
            NotifyClosed();
        };
        Layout(window);

        void Resize(object? sender, View.LayoutChangeEventArgs args) => Current.Layout(window);
    }

    private void Present(Dialog sheet)
    {
        if (sheet.CurrentFocus is EditText input)
        {
            input.ClearFocus();
            if (ui.Activity.GetSystemService(Android.Content.Context.InputMethodService)
                is Android.Views.InputMethods.InputMethodManager keyboard)
            {
                keyboard.HideSoftInputFromWindow(input.WindowToken, 0);
            }
        }
        sheet.SetContentView(contents);
        sheet.SetCancelable(cancelable);
        Layout(sheet.Window!);
    }

    private void Layout(Window window)
    {
        var size = WorkbenchWindow.Read(ui.Activity);
        if (fullScreen)
        {
            var spacing = Metric("librarySpacing");
            var height = Metric("libraryHeaderHeight");
            var heading = (LinearLayout.LayoutParams)Header.LayoutParameters!;
            heading.Height = height;
            Header.LayoutParameters = heading;
            Rows.SetPadding(spacing, spacing, spacing, spacing);
            var button = (FrameLayout.LayoutParams)CloseButton.LayoutParameters!;
            button.LeftMargin = spacing;
            button.Height = height;
            CloseButton.LayoutParameters = button;
            if (backIcon is not null)
            {
                var icon = (FrameLayout.LayoutParams)backIcon.LayoutParameters!;
                icon.LeftMargin = spacing + ui.Unit(11);
                backIcon.LayoutParameters = icon;
            }
            window.SetGravity(GravityFlags.Center);
            window.SetLayout(size.Width, -1);
            return;
        }
        var compact = size.Compact;
        var landscapePhone = size.LandscapePhone;
        var roundTop = compact && !landscapePhone;
        if (roundTop != compactBackground || landscapePhone != fullScreenLandscape)
        {
            compactBackground = roundTop;
            fullScreenLandscape = landscapePhone;
            UpdateBackground();
        }
        var header = (LinearLayout.LayoutParams)Header.LayoutParameters!;
        header.Height = Metric(landscapePhone ? "landscapePhoneSheetHeaderHeight" :
            compact ? "sheetHeaderHeight" : "regularSheetHeaderHeight");
        Header.LayoutParameters = header;
        var formInset = Metric(landscapePhone ? "landscapePhoneFormHorizontalInset" : "formHorizontalInset");
        Rows.SetPadding(formInset, Metric(landscapePhone ? "landscapePhoneFormTopInset" : "formTopInset"), formInset, ui.Unit(16));
        var close = (FrameLayout.LayoutParams)CloseButton.LayoutParameters!;
        close.LeftMargin = Metric(landscapePhone ? "landscapePhoneSheetCloseInset" : compact ? "sheetCloseInset" : "regularSheetCloseInset");
        if (backIcon is not null)
        {
            if (compact && !landscapePhone)
            {
                close.LeftMargin = ui.Unit(20);
            }
            close.Width = close.Height = ui.Unit(44);
            var icon = (FrameLayout.LayoutParams)backIcon.LayoutParameters!;
            icon.LeftMargin = close.LeftMargin + ui.Unit(11);
            backIcon.LayoutParameters = icon;
        }
        CloseButton.LayoutParameters = close;
        var englishClose = isCloseAction && !ui.IsChinese;
        var closeWidth = landscapePhone && !isCloseAction
            ? englishClose ? "landscapePhoneSheetCloseEnglishMinimumWidth" : "landscapePhoneSheetCloseMinimumWidth"
            : englishClose ? "regularSheetCloseEnglishMinimumWidth" : "regularSheetCloseMinimumWidth";
        CloseButton.SetMinimumWidth(backIcon is not null ? ui.Unit(44) :
            compact && !landscapePhone && !isCloseAction ? ui.Unit(42) : Metric(closeWidth));
        window.SetGravity(compact ? GravityFlags.Bottom | GravityFlags.CenterHorizontal : GravityFlags.Center);
        var placement = window.Attributes!;
        placement.Y = compact ? 0 : -Metric("regularSheetCenterTopOffset");
        window.Attributes = placement;
        var margin = ui.Unit(36);
        // Keep room above and below a regular sheet when the tablet window is short.
        var verticalMargin = Math.Max(margin, 2 * Metric("regularSheetHeaderHeight"));
        window.SetLayout(compact ? size.Width : Math.Max(1, Math.Min(size.Width - margin, Metric("regularSheetWidth"))),
            compact ? size.Height : Math.Max(1, Math.Min(size.Height - verticalMargin, Metric("regularSheetHeight"))));
    }

    internal void Dismiss()
    {
        if (parent is { } previous && Root.dialog is { } sheet)
        {
            previous.child = null;
            NotifyClosed();
            previous.Present(sheet);
        }
        else
        {
            dialog?.Dismiss();
        }
    }

    private void NotifyClosed()
    {
        child?.NotifyClosed();
        child = parent = null;
        Closed?.Invoke();
    }

    private void RequestClose()
    {
        if (closeRequested is { } request)
        {
            ui.Run(request);
        }
        else
        {
            Dismiss();
        }
    }

    private void HandleBack()
    {
        if (fullScreen)
        {
            RequestClose();
        }
        else
        {
            Dismiss();
        }
    }

    internal void CaptureClose(Action request) => closeRequested = request;

    internal void SetCancelable(bool enabled)
    {
        cancelable = enabled;
        if (Root.Current == this)
        {
            Root.dialog?.SetCancelable(enabled);
        }
    }

    internal void CaptureKeys(Func<KeyEvent, bool> handle) => keyHandler = handle;
}
