using Android.Views;
using Android.Graphics;
using Android.Views.Accessibility;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchToolbarButton : FrameLayout
{
    private readonly WorkbenchUi ui;
    private readonly WorkbenchIcon glyph;
    private readonly Color foreground;

    internal static int Size(WorkbenchUi ui) => ui.Unit(WorkbenchDesign.Metric("toolbarButtonSize"));
    internal static int Spacing(WorkbenchUi ui) => ui.Unit(WorkbenchDesign.Metric("toolbarButtonSpacing"));
    internal bool Checkable { get; init; }

    internal WorkbenchToolbarButton(WorkbenchUi ui, string title, string icon, Color? foreground = null, string? caption = null) : base(ui.Activity)
    {
        this.ui = ui;
        this.foreground = foreground ?? ui.Secondary;
        var iconSize = WorkbenchDesign.Metric("toolbarButtonIconSize");
        var side = ui.Unit(iconSize);
        glyph = ui.Icon(icon, this.foreground, iconSize);
        if (caption is null)
        {
            AddView(glyph, new LayoutParams(side, side, GravityFlags.Center));
        }
        else
        {
            var content = ui.Stack(true);
            content.SetGravity(GravityFlags.CenterVertical);
            content.SetPadding(ui.Unit(8), 0, ui.Unit(8), 0);
            content.AddView(glyph, side, side);
            var label = ui.Label(caption, 12, true);
            label.SetTextColor(this.foreground);
            label.SetMaxLines(1);
            label.SetMaxWidth(ui.Unit(100));
            label.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            label.ImportantForAccessibility = ImportantForAccessibility.No;
            content.AddView(label, new LinearLayout.LayoutParams(-2, -2) { MarginStart = ui.Unit(4) });
            AddView(content, new LayoutParams(-2, -1, GravityFlags.Center));
        }
        Focusable = true;
        ContentDescription = caption is null ? ui.L(title) : $"{ui.L(title)}，{caption}";
        ToolbarToolTip.Attach(ui, this);
    }

    internal void SetState(bool selected, bool enabled = true)
    {
        if (Selected != selected)
        {
            Selected = selected;
            glyph.SetColor(selected ? ui.Accent : foreground);
            Background = selected
                ? ui.Background(WorkbenchUi.WithOpacity(ui.Accent, WorkbenchDesign.Metric("toolbarButtonSelectedOpacity")),
                    WorkbenchDesign.Metric("toolbarButtonRadius"))
                : null;
        }
        Enabled = enabled;
        Alpha = enabled ? 1 : WorkbenchDesign.Metric("toolbarButtonDisabledOpacity");
    }

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info != null)
        {
            info.ClassName = Checkable ? "android.widget.ToggleButton" : "android.widget.Button";
            if (Checkable)
            {
                info.Checkable = true;
                if (OperatingSystem.IsAndroidVersionAtLeast(36))
                {
                    info.CheckedState = Selected ? CheckedState.True : CheckedState.False;
                }
                else
                {
                    info.Checked = Selected;
                }
            }
        }
    }
}
