using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchUi
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> translations = new(ReadTranslations);
    internal Activity Activity
    {
        get;
    }
    internal IWorkbenchHost Host
    {
        get;
    }
    internal int Unit(float dp) => (int)Math.Round(dp * Activity.Resources!.DisplayMetrics!.Density);
    internal bool Dark => Host.Settings.Number("Theme") switch
    {
        1 => false,
        2 => true,
        _ => (Activity.Resources!.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes
    };
    internal Color Canvas => WorkbenchDesign.Color("canvas", Dark);
    internal Color Panel => WorkbenchDesign.Color("panel", Dark);
    internal Color Inset => WorkbenchDesign.Color("inset", Dark);
    internal Color Line => WorkbenchDesign.Color("separator", Dark);
    internal Color Foreground => Color.ParseColor(Dark ? "#EEF1F5" : "#192630");
    internal Color Secondary => Color.ParseColor(Dark ? "#AAB4C0" : "#596876");
    internal Color Accent => Host.Settings["AccentColor"]?.ToString() is { Length: > 0 } custom
        ? FromCss(custom, WorkbenchDesign.Color("defaultAccent", Dark))
        : WorkbenchDesign.Color("defaultAccent", Dark);

    internal static Color FromCss(string color, string fallback)
    {
        return FromCss(color, Color.ParseColor(fallback));
    }

    private static Color FromCss(string color, Color fallback)
    {
        try
        {
            if (color.Length == 9 && color.StartsWith('#'))
            {
                color = "#" + color[7..] + color.Substring(1, 6);
            }
            return Color.ParseColor(color);
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    internal WorkbenchUi(Activity activity, IWorkbenchHost host)
    {
        Activity = activity;
        Host = host;
    }

    private static IReadOnlyDictionary<string, string> ReadTranslations()
    {
        var entries = new Dictionary<string, string>(WorkbenchStrings.English, StringComparer.Ordinal);
        using var stream = typeof(WorkbenchUi).Assembly.GetManifestResourceStream("AegiNext.Mobile.en.strings");
        if (stream == null)
        {
            return entries;
        }
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } row)
        {
            var split = row.IndexOf("\" = \"", StringComparison.Ordinal);
            if (split > 1 && row.EndsWith("\";", StringComparison.Ordinal))
            {
                entries[row[1..split]] = Regex.Unescape(row[(split + 5)..^2]);
            }
        }
        return entries;
    }

    internal string L(string key) => Translate(key, Host.Settings);
    internal bool IsChinese => UsesChinese(Host.Settings);

    internal T Identify<T>(T view, string resourceName) where T : View
    {
        var id = Activity.Resources!.GetIdentifier(resourceName, "id", Activity.PackageName);
        if (id != 0)
        {
            view.Id = id;
        }
        return view;
    }

    internal static string Translate(string key, JsonObject settings)
    {
        return UsesChinese(settings) ? key : translations.Value.GetValueOrDefault(key, key);
    }

    private static bool UsesChinese(JsonObject settings)
    {
        var language = settings.Text("Language", "system");
        var locale = language == "system"
            ? global::Android.App.Application.Context.Resources?.Configuration?.Locales?.Get(0)?.ToLanguageTag() ?? CultureInfo.CurrentUICulture.Name
            : language;
        return locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }

    internal void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            Error(error.GetBaseException().Message);
        }
    }

    internal void Error(string message)
    {
        if (Activity.IsFinishing || Activity.IsDestroyed)
        {
            return;
        }
        new AlertDialog.Builder(Activity).SetTitle("AegiNext")!.SetMessage(L(message))!.SetPositiveButton(L("好"), (_, _) =>
        {
        })!.Show();
    }

    internal LinearLayout Stack(bool horizontal = false)
    {
        return new(Activity)
        {
            Orientation = horizontal ? Android.Widget.Orientation.Horizontal : Android.Widget.Orientation.Vertical
        };
    }

    internal TextView Label(string text, float size = 14, bool bold = false)
    {
        var label = new TextView(Activity) { Text = text, TextSize = size, Gravity = GravityFlags.CenterVertical };
        label.SetTextColor(Foreground);
        if (bold)
        {
            label.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        }
        label.SetPadding(Unit(7), Unit(3), Unit(7), Unit(3));
        return label;
    }

    internal TextView Button(string title, Action action, bool selected = false, string? symbol = null)
        => Button(title, _ => action(), selected, symbol);

    internal TextView Button(string title, Action<View> action, bool selected = false, string? symbol = null)
    {
        var button = Label(symbol ?? L(title), symbol == null ? 14 : 19, selected);
        button.ContentDescription = L(title);
        button.Gravity = GravityFlags.Center;
        button.SetTextColor(selected ? Accent : Foreground);
        button.SetMinimumHeight(Unit(38));
        button.SetMinimumWidth(Unit(symbol == null ? 42 : 38));
        button.SetPadding(Unit(8), Unit(3), Unit(8), Unit(3));
        button.Focusable = true;
        button.Click += (_, _) => Run(() => action(button));
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
        {
            button.TooltipText = L(title);
        }
        return button;
    }

    internal WorkbenchIcon Icon(string name, Color color, float size = 19)
    {
        return new(Activity, name, color, Unit(size))
        {
            ImportantForAccessibility = ImportantForAccessibility.No
        };
    }

    internal FrameLayout IconButton(string title, string icon, Action action, Color color)
        => IconButton(title, icon, _ => action(), color);

    internal FrameLayout IconButton(string title, string icon, Action<View> action, Color color)
    {
        var button = new FrameLayout(Activity)
        {
            ContentDescription = L(title),
            TooltipText = L(title),
            Focusable = true
        };
        button.Click += (_, _) => Run(() => action(button));
        button.AddView(Icon(icon, color), new FrameLayout.LayoutParams(Unit(22), Unit(22), GravityFlags.Center));
        return button;
    }

    internal WorkbenchToolbarButton ToolbarButton(string title, string icon, Action action, bool selected = false, bool enabled = true,
        bool checkable = false, Color? foreground = null, string? caption = null)
        => ToolbarButton(title, icon, _ => action(), selected, enabled, checkable, foreground, caption);

    internal WorkbenchToolbarButton ToolbarButton(string title, string icon, Action<View> action, bool selected = false, bool enabled = true,
        bool checkable = false, Color? foreground = null, string? caption = null)
    {
        var button = new WorkbenchToolbarButton(this, title, icon, foreground, caption) { Checkable = checkable };
        button.Click += (_, _) => Run(() => action(button));
        button.SetState(selected, enabled);
        return button;
    }

    internal View Separator(Color? tint = null)
    {
        var separator = new View(Activity);
        separator.SetBackgroundColor(tint ?? Line);
        return separator;
    }

    internal static Color WithOpacity(Color color, float opacity)
    {
        return new Color(color.R, color.G, color.B, (int)Math.Round(opacity * color.A));
    }

    internal static LinearLayout.LayoutParams Grow(bool horizontal = false)
    {
        return horizontal ? new(0, -1, 1) : new(-1, 0, 1);
    }

    internal ScrollView Scroll(View child)
    {
        var scroll = new ScrollView(Activity) { FillViewport = true };
        scroll.AddView(child);
        return scroll;
    }

    internal HorizontalScrollView Strip(View child)
    {
        var scroll = new HorizontalScrollView(Activity) { HorizontalScrollBarEnabled = false };
        scroll.AddView(child);
        return scroll;
    }

    internal GradientDrawable Background(Color color, bool border = true)
    {
        return Background(color, 9, border);
    }

    internal GradientDrawable Background(Color color, float radius, bool border = false)
    {
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(Unit(radius));
        if (border)
        {
            shape.SetStroke(Unit(1), Line);
        }
        return shape;
    }

    internal void Menu(View anchor, IEnumerable<(string Label, Action Select)> entries)
        => Menu(anchor, entries.Select(item => new WorkbenchMenuItem(item.Label, item.Select)));

    internal void Menu(View anchor, IEnumerable<WorkbenchMenuItem> entries, (float X, float Y)? point = null)
        => new WorkbenchSelectionMenu(this, entries).Show(anchor, point);

    internal void ContextMenu(View anchor, Func<IEnumerable<WorkbenchMenuItem>> entries, Func<bool>? allowed = null)
    {
        (float X, float Y)? touch = null;
        anchor.Touch += (_, args) =>
        {
            args.Handled = false;
            if (args.Event is { } motion)
            {
                if (motion.ActionMasked == MotionEventActions.Down)
                {
                    touch = (motion.GetX(), motion.GetY());
                }
                else if (motion.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
                {
                    touch = null;
                }
            }
        };
        anchor.LongClick += (_, args) =>
        {
            args.Handled = allowed?.Invoke() != false;
            if (args.Handled)
            {
                Run(() => Menu(anchor, entries(), touch));
            }
        };
    }

    internal void Fields(string title, IEnumerable<(string Label, string Value)> rows, Action<string[]> submit)
    {
        var content = Stack();
        content.SetPadding(Unit(16), Unit(6), Unit(16), Unit(6));
        var fields = new List<EditText>();
        foreach (var row in rows)
        {
            content.AddView(Label(L(row.Label)));
            var field = new EditText(Activity) { Text = row.Value, TextSize = 16, ContentDescription = L(row.Label) };
            field.SetSelectAllOnFocus(true);
            content.AddView(field);
            fields.Add(field);
        }
        var dialog = new AlertDialog.Builder(Activity).SetTitle(L(title))!.SetView(Scroll(content))!
            .SetPositiveButton(L("应用"), (_, _) =>
            {
            })!.SetNegativeButton(L("取消"), (_, _) =>
            {
            })!.Show()!;
        dialog.GetButton((int)Android.Content.DialogButtonType.Positive)!.Click += (_, _) => Run(() =>
        {
            submit(fields.Select(field => field.Text ?? "").ToArray());
            dialog.Dismiss();
        });
    }

    internal void Prompt(string title, string value, Action<string> submit)
    {
        Fields(title, [(title, value)], values => submit(values[0]));
    }

    internal void Confirm(string title, Action action)
    {
        new AlertDialog.Builder(Activity).SetMessage(L(title))!.SetPositiveButton(L("确认"), (_, _) => Run(action))!
            .SetNegativeButton(L("取消"), (_, _) =>
            {
            })!.Show();
    }

    internal JsonObject Command(string kind, JsonObject? args = null)
    {
        args ??= new();
        args["kind"] = kind;
        return Host.Execute(args);
    }
}
