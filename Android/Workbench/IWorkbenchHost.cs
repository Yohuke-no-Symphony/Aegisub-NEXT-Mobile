using Android.Views;
using AegiNext.Application.Workspace;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal interface IWorkbenchHost
{
    JsonObject State
    {
        get;
    }
    JsonObject Settings
    {
        get;
    }
    JsonArray Tasks
    {
        get;
    }
    double PositionSeconds
    {
        get;
    }
    double DurationSeconds
    {
        get;
    }
    bool IsPlaying
    {
        get;
    }
    bool CanPasteClips
    {
        get;
    }
    View Preview
    {
        get;
    }
    event Action? Changed;
    event Action? TasksChanged;
    event Action? AudioAnalysisChanged;
    event Action? PausedPositionChanged;
    AudioAnalysisSnapshot? AudioSnapshot { get; }
    PlaybackSpan? TimelineSelection { get; }
    bool LoopPlayback { get; }
    ProjectWorkspaceState ProjectWorkspace { get; }
    long ProjectWorkspaceGeneration { get; }
    void SetWorkspaceSelection(string? track, string? cue, string? layer);
    void SetWorkspaceFollow(bool follow);
    void SetWorkspaceViewport(WorkspaceTimelineViewport viewport);
    void SetWorkspaceCollapsed(IEnumerable<string> ids);
    void Seek(double seconds);
    void SetTimelineSelection(PlaybackSpan selection);
    void ClearTimelineSelectionAndSeek(double seconds);
    void ToggleLoopPlayback();
    void TogglePlayback();
    string? WorkspaceSection(bool styles);
    void SetWorkspaceSection(bool styles, string value);
    JsonObject Execute(JsonObject command);
    JsonObject Query(JsonObject request);
    Task<string> ReadVideoTimingIndex(CancellationToken token);
    void Perform(string action, JsonObject? options = null);
}
