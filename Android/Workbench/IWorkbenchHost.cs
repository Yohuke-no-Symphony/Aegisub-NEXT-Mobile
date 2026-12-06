using Android.Views;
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
    event Action? PausedPositionChanged;
    void Seek(double seconds);
    void TogglePlayback();
    JsonObject Execute(JsonObject command);
    JsonObject Query(JsonObject request);
    Task<string> ReadVideoTimingIndex(CancellationToken token);
    void Perform(string action, JsonObject? options = null);
}
