namespace AegiNext.Mobile.AndroidApp;

internal sealed class ProjectAssetBrowserState
{
    private string? projectId;

    internal string? Folder { get; set; }
    internal string Search { get; set; } = "";
    internal bool ShowingFolders { get; set; }
    internal HashSet<string> CollapsedFolders { get; } = [];

    internal void Synchronize(string project)
    {
        if (project == projectId)
        {
            return;
        }
        projectId = project;
        Folder = null;
        Search = "";
        ShowingFolders = false;
        CollapsedFolders.Clear();
    }
}
