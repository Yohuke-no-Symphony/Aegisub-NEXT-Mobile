using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost : IWorkbenchHost, IDisposable
{
    private const int PICK_DOCUMENT = 4101;
    private readonly Activity activity;
    private readonly DocumentStore documents;
    private readonly MediaPreview media;
    private readonly string root;
    private readonly string window;
    private readonly string library;
    private readonly string settingsFile;
    private MobileEngineSession core = new();
    private JsonObject state = new();
    private JsonObject session;
    private JsonObject preferences;
    private JsonArray recent;
    private JsonArray timingTasks = [];
    private JsonArray candidates = [];
    private JsonObject snapBoundaries = new();
    private JsonArray? visible;
    private string? projectUri;
    private string? treeUri;
    private string projectDirectory;
    private string? mediaFile;
    private string? selectedFile;
    private string? pcmFile;
    private int? videoIndex;
    private int? audioIndex;
    private CancellationTokenSource audioWork = new();
    private CancellationTokenSource? timingWork;
    private int mediaGeneration;
    private int documentGeneration;
    private bool welcome;
    private bool dirty;
    private bool disposed;
    private string? pendingAction;
    private JsonObject pendingOptions = new();
    private readonly Handler main = new(Looper.MainLooper!);

    internal WorkbenchHost(Activity activity, Bundle? savedInstanceState)
    {
        this.activity = activity;
        root = activity.FilesDir!.AbsolutePath;
        window = savedInstanceState?.GetString("workbench.window") ?? WindowForTask(activity.TaskId);
        library = Directory.CreateDirectory(Path.Combine(root, "personal", "library")).FullName;
        settingsFile = Path.Combine(root, "settings.aegisettings");
        documents = new(activity);
        projectDirectory = Directory.CreateDirectory(Path.Combine(root, "windows", window, "assets")).FullName;
        session = ReadJson(SessionFile);
        recent = File.Exists(RecentFile) ? JsonNode.Parse(File.ReadAllText(RecentFile))!.AsArray() : [];
        preferences = LoadPreferences();
        if (savedInstanceState?.GetString("picker.action") is { } action)
        {
            pendingAction = action;
            pendingOptions = JsonNode.Parse(savedInstanceState.GetString("picker.options") ?? "{}")!.AsObject();
        }
        media = new(activity, () => (core, projectDirectory, visible?.DeepClone().AsArray(), Origin, CanvasAspect, (int?)preferences["PreviewQuality"] ?? 0), ShowError);
        media.SetVolume((double?)preferences["Volume"] ?? 1);
        state = EngineJson.Object(core.Query(EngineJson.Bytes(new JsonObject { ["kind"] = "state", ["directory"] = library })));
        welcome = true;
        VideoJobStore.Recover(activity);
        VideoJobStore.Changed += OnJobChanged;
        if (savedInstanceState?.GetBoolean("workbench.active") == true && File.Exists(DraftFile))
        {
            RestoreDraft();
        }
        if (activity.Intent?.Action == Intent.ActionView && savedInstanceState is null)
        {
            main.Post(() => OnNewIntent(activity.Intent));
        }
        Decorate();
    }

    private string WindowForTask(int taskId)
    {
        var prefs = activity.GetSharedPreferences("windows", FileCreationMode.Private)!;
        var key = taskId.ToString();
        var latest = prefs.GetString("last", null);
        var otherTasks = ((ActivityManager)activity.GetSystemService(Context.ActivityService)!).AppTasks?
            .Select(task => task.TaskInfo?.TaskId).Where(id => id.HasValue && id.Value != taskId).ToArray() ?? [];
        var id = prefs.GetString(key, null) ?? (otherTasks.Length == 0 ? latest : null) ?? Guid.NewGuid().ToString("N");
        prefs.Edit()!.PutString(key, id)!.PutString("last", id)!.Apply();
        return id;
    }

    private string SessionFile => Path.Combine(root, "windows", window, "session.json");
    private string DraftFile => Path.Combine(root, "windows", window, "draft.aeginext");
    private string RecentFile => Path.Combine(root, "recent.json");
    private static JsonObject ReadJson(string file) => File.Exists(file) ? EngineJson.Object(File.ReadAllBytes(file)) : new();
    private double Origin => EngineJson.Seconds(state["media"]?["playbackOrigin"]);
    private double CanvasAspect => (double?)state["width"] / (double?)state["height"] ?? 16d / 9;
    private string L(string key) => WorkbenchUi.Translate(key, preferences);
    public JsonObject State => state;
    public JsonObject Settings => preferences;
    public JsonArray Tasks => new(timingTasks.Concat(VideoJobStore.List(activity)).Select(n => n?.DeepClone()).ToArray());
    public double PositionSeconds => media.Position + Origin;
    public double DurationSeconds => Math.Max(media.Duration + Origin, (state["sceneTracks"]?.AsArray() ?? [])
        .SelectMany(track => track?["clips"]?.AsArray() ?? []).Select(clip => EngineJson.Seconds(clip?["end"])).DefaultIfEmpty(0).Max());
    public bool IsPlaying => media.Playing;
    public View Preview => media.View;
    public event Action? Changed;

    public void Seek(double seconds) => media.Seek(seconds - Origin);
    public void TogglePlayback() => media.Toggle();

    private void OnJobChanged()
    {
        activity.RunOnUiThread(() =>
        {
            if (!disposed)
            {
                Changed?.Invoke();
            }
        });
    }

    private void Decorate()
    {
        state["welcome"] = welcome;
        state["hasRecovery"] = File.Exists(DraftFile) && (bool?)session["dirty"] == true;
        state["recentProjects"] = recent.DeepClone();
        state["visibleTrackIds"] = visible?.DeepClone();
        state["timingCandidates"] = candidates.DeepClone();
        state["snapBoundaries"] = snapBoundaries.DeepClone();
    }

    private void Refresh()
    {
        Decorate();
        media.Dirty();
        Changed?.Invoke();
    }

    private void Scope(JsonObject request)
    {
        request["directory"] ??= library;
        request["projectDirectory"] ??= projectDirectory;
    }

    public JsonObject Execute(JsonObject command)
    {
        Scope(command);
        var kind = (string?)command["kind"];
        var value = EngineJson.Object(core.Command(EngineJson.Bytes(command)));
        if (value["tracks"] is not null)
        {
            state = value;
            dirty = true;
            SaveDraft();
            Refresh();
        }
        return value;
    }

    public JsonObject Query(JsonObject request)
    {
        if ((string?)request["kind"] == "assetLocalPath")
        {
            var id = (string?)request["assetId"];
            var image = state["assetLibrary"]?["images"]?.AsArray().FirstOrDefault(row => row?["id"]?.ToString() == id);
            var relative = (string?)image?["relativePath"];
            var path = string.IsNullOrEmpty(relative) ? (string?)image?["externalPath"] : Path.GetFullPath(relative, projectDirectory);
            var readable = path is not null && Path.IsPathFullyQualified(path) &&
                Path.GetFullPath(path).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path);
            return new JsonObject { ["path"] = readable ? path : null };
        }
        if ((string?)request["kind"] == "audioGraph")
        {
            return AudioAnalysis.Graph(pcmFile, (double?)request["start"] ?? 0, (double?)request["end"] ?? DurationSeconds,
                (int?)request["width"] ?? 320, Settings.At("AudioAnalysis.Recipe"), audioWork.Token);
        }
        Scope(request);
        return EngineJson.Object(core.Query(EngineJson.Bytes(request)));
    }

    private void SaveDraft()
    {
        if (welcome)
        {
            return;
        }
        session["projectUri"] = projectUri;
        session["treeUri"] = treeUri;
        session["directory"] = projectDirectory;
        session["position"] = media.Position;
        session["mediaFile"] = mediaFile;
        session["visible"] = visible?.DeepClone();
        session["dirty"] = dirty;
        var bytes = core.Save();
        DocumentStore.AtomicWrite(DraftFile, stream => stream.Write(bytes));
        DocumentStore.AtomicWrite(SessionFile, stream => stream.Write(EngineJson.Bytes(session)));
    }

    internal void OnSaveInstanceState(Bundle bundle)
    {
        SaveDraft();
        bundle.PutString("workbench.window", window);
        bundle.PutBoolean("workbench.active", !welcome);
        bundle.PutString("picker.action", pendingAction);
        bundle.PutString("picker.options", pendingOptions.ToJsonString());
    }

    internal void OnNewIntent(Intent? intent)
    {
        if (intent?.Action == Intent.ActionView && intent.Data is { } uri)
        {
            SwitchProject(() =>
            {
                documents.Remember(uri, intent.Flags);
                return OpenDocument(uri);
            });
        }
    }

    internal void OnPause()
    {
        media.Pause();
        SaveDraft();
    }

    private void ShowError(Exception error)
    {
        if (!disposed && !activity.IsFinishing)
        {
            new AlertDialog.Builder(activity).SetTitle("AegiNext")!.SetMessage(L(error.Message))!.SetPositiveButton(global::Android.Resource.String.Ok, (_, _) => { })!.Show();
        }
    }

    private async void Guard(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            ShowError(error);
        }
    }

    private void SwitchProject(Func<Task> action)
    {
        if (!dirty || welcome)
        {
            Guard(action);
            return;
        }
        new AlertDialog.Builder(activity).SetTitle(L("切换工程"))!.SetMessage(L("放弃当前未保存的修改？"))!
            .SetNegativeButton(L("取消"), (_, _) => { })!.SetPositiveButton(L("放弃修改"), (_, _) => Guard(action))!.Show();
    }

    public void Dispose()
    {
        disposed = true;
        VideoJobStore.Changed -= OnJobChanged;
        main.RemoveCallbacksAndMessages(null);
        audioWork.Cancel();
        timingWork?.Cancel();
        media.Dispose();
        if (selectedFile is not null && selectedFile != mediaFile)
        {
            File.Delete(selectedFile);
        }
        core.Dispose();
        main.Dispose();
    }
}
