namespace AegiNext.Mobile.AndroidApp;

internal sealed record WorkbenchMenuItem(string Label, Action? Select = null, bool Selected = false,
    string? Icon = null, bool Destructive = false, bool StartsSection = false,
    Func<IEnumerable<WorkbenchMenuItem>>? Children = null, string? ResourceName = null)
{
    internal bool Enabled => Select != null || Children != null;
}
