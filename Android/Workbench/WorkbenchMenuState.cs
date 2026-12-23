namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchMenuState
{
    private readonly Stack<(WorkbenchMenuItem[] Items, int Index)> parents = new();

    internal WorkbenchMenuState(IEnumerable<WorkbenchMenuItem> entries)
    {
        Items = entries.ToArray();
        FocusIndex = SelectedIndex();
    }

    internal WorkbenchMenuItem[] Items { get; private set; }
    internal int FocusIndex { get; private set; }
    internal string? ParentLabel => parents.TryPeek(out var entry) ? entry.Items[entry.Index].Label : null;
    internal bool Closed { get; private set; }

    internal Action? Activate(int index)
    {
        if (Closed || (uint)index >= (uint)Items.Length)
        {
            return null;
        }
        var item = Items[index];
        if (item.Children != null)
        {
            var next = item.Children().ToArray();
            if (next.Length > 0)
            {
                parents.Push((Items, index));
                Items = next;
                FocusIndex = SelectedIndex();
            }
        }
        else if (item.Select != null)
        {
            Close();
            return item.Select;
        }
        return null;
    }

    internal void Back()
    {
        if (!Closed && parents.TryPop(out var parent))
        {
            (Items, FocusIndex) = parent;
            return;
        }
        Close();
    }

    internal void Close()
    {
        Closed = true;
        parents.Clear();
    }

    private int SelectedIndex() => Math.Max(0, Array.FindIndex(Items, item => item.Selected));
}
