using Android.Graphics;
using Android.OS;
using AndroidX.Core.View.Accessibility;
using AndroidX.CustomView.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TimelineAccessibility(TimelineSurface surface) : ExploreByTouchHelper(surface)
{
    private readonly Dictionary<string, int> identifiers = new(StringComparer.Ordinal);
    private readonly Dictionary<int, TimelineAccessibilityItem> visible = new();

    protected override int GetVirtualViewAt(float x, float y)
    {
        RefreshVisible();
        var id = visible.FirstOrDefault(entry => entry.Value.Bounds.Contains((int)x, (int)y)).Key;
        return id > 0 ? id : int.MinValue;
    }

    protected override void GetVisibleVirtualViews(IList<Java.Lang.Integer>? virtualViewIds)
    {
        if (virtualViewIds is null)
        {
            return;
        }
        RefreshVisible();
        foreach (var id in visible.Keys)
        {
            virtualViewIds.Add(Java.Lang.Integer.ValueOf(id)!);
        }
    }

    protected override void OnPopulateNodeForVirtualView(int virtualViewId, AccessibilityNodeInfoCompat? node)
    {
        if (node is null)
        {
            return;
        }
        if (!visible.TryGetValue(virtualViewId, out var item))
        {
            node.ContentDescription = "";
            SetBoundsInScreenFromBoundsInParent(node, new Rect(-2, -2, -1, -1));
            return;
        }
        node.ContentDescription = item.Label;
        if (item.ResourceName is { } resourceName)
        {
            node.ViewIdResourceName = $"{surface.Context!.PackageName}:id/{resourceName}";
        }
        SetBoundsInScreenFromBoundsInParent(node, item.Bounds);
        node.Selected = item.Selected;
        if (item.Activate is not null)
        {
            node.ClassName = "android.widget.Button";
            node.Clickable = true;
            node.AddAction(AccessibilityNodeInfoCompat.ActionClick);
        }
        if (item.ShowMenu is not null)
        {
            node.LongClickable = true;
            node.AddAction(AccessibilityNodeInfoCompat.ActionLongClick);
        }
        if (item.Adjust is not null)
        {
            node.ClassName = "android.widget.SeekBar";
            node.Scrollable = true;
            node.AddAction(AccessibilityNodeInfoCompat.ActionScrollForward);
            node.AddAction(AccessibilityNodeInfoCompat.ActionScrollBackward);
        }
    }

    protected override bool OnPerformActionForVirtualView(int virtualViewId, int action, Bundle? arguments)
    {
        RefreshVisible();
        if (!visible.TryGetValue(virtualViewId, out var item))
        {
            return false;
        }
        switch (action)
        {
            case AccessibilityNodeInfoCompat.ActionClick when item.Activate is { } activate:
                activate();
                break;
            case AccessibilityNodeInfoCompat.ActionLongClick when item.ShowMenu is { } showMenu:
                showMenu();
                break;
            case AccessibilityNodeInfoCompat.ActionScrollForward when item.Adjust is { } adjust:
                adjust(1);
                break;
            case AccessibilityNodeInfoCompat.ActionScrollBackward when item.Adjust is { } adjust:
                adjust(-1);
                break;
            default:
                return false;
        }
        InvalidateRoot();
        return true;
    }

    private void RefreshVisible()
    {
        visible.Clear();
        foreach (var item in surface.AccessibilityItems())
        {
            if (!identifiers.TryGetValue(item.Key, out var id))
            {
                id = identifiers.Count + 1;
                identifiers.Add(item.Key, id);
            }
            visible.Add(id, item);
        }
    }
}
