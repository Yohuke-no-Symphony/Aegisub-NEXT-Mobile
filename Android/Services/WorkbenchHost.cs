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
    private MobileKoumoriSession koumori;
    private readonly MobileKoumoriBackend diagnosticBackend;
    private MobileKoumoriBackend currentBackend;
    private readonly bool koumoriDiagnostics;
    private readonly string root;
    private readonly string window;
    private readonly string library;
    private readonly string settingsFile;
    private MobileEngineSession core = new();
    private JsonObject state = new();
    private JsonObject session;
    private JsonObject preferences;
    private JsonArray recent;
    private readonly JsonArray analysisTasks = [];
    private JsonObject? currentTimingTask;
    private JsonObject snapBoundaries = new();
    private JsonArray? visible;
    private string? projectUri;
    private string? treeUri;
    private string projectDirectory;
    private string? mediaFile;
    private string? selectedFile;
    private int? videoIndex;
    private int? audioIndex;
    private int mediaStreamCount;
    private double mediaFrameRate;
    private string? mediaIssue;
    private bool projectAccessNeedsRenewal;
    private bool projectRecovered;
    private bool projectBusy;
    private (Uri Uri, ActivityFlags Flags)? deferredProjectOpen;
    private MobileEngineSession? clipboardCore;
    private string? clipboardProject;
    private string? settingsTransferStatus;
    private string? authorizingVideoJob;
    private CancellationTokenSource? timingWork;
    private int documentGeneration;
    private bool welcome;
    private bool dirty;
    private bool disposed;
    private string? pendingAction;
    private JsonObject pendingOptions = new();
    private ProjectMergePanel? mergePanel;
    private readonly Handler main = new(Looper.MainLooper!);

    internal WorkbenchHost(Activity activity, Bundle? savedInstanceState)
    {
        this.activity = activity;
        koumoriDiagnostics = System.Environment.GetEnvironmentVariable("AEGINEXT_KOUMORI_DIAGNOSTICS") == "1";
        var backendName = System.Environment.GetEnvironmentVariable("AEGINEXT_KOUMORI_BACKEND");
        if (koumoriDiagnostics)
        {
            backendName = activity.Intent?.GetStringExtra("aeginext.koumori.backend") ?? backendName;
        }
        diagnosticBackend = backendName?.ToLowerInvariant() switch
        {
            "cpu" => MobileKoumoriBackend.Cpu,
            "qnn" => MobileKoumoriBackend.Qnn,
            "nnapi" => MobileKoumoriBackend.Nnapi,
            _ => MobileKoumoriBackend.Auto
        };
        currentBackend = diagnosticBackend;
        koumori = TimingSession(currentBackend);
        root = activity.FilesDir!.AbsolutePath;
        window = savedInstanceState?.GetString("workbench.window") ?? WindowForTask(activity.TaskId);
        library = Directory.CreateDirectory(Path.Combine(root, "personal", "library")).FullName;
        settingsFile = Path.Combine(root, "settings.aegisettings");
        documents = new(activity);
        projectDirectory = Directory.CreateDirectory(Path.Combine(root, "windows", window, "assets")).FullName;
        session = ReadJson(SessionFile);
        recent = File.Exists(RecentFile) ? JsonNode.Parse(File.ReadAllText(RecentFile))!.AsArray() : [];
        preferences = LoadPreferences();
        LoadWorkspacePreferences();
        if (savedInstanceState?.GetString("picker.action") is { } action)
        {
            pendingAction = action;
            pendingOptions = JsonNode.Parse(savedInstanceState.GetString("picker.options") ?? "{}")!.AsObject();
        }
        media = new(activity, () => (core, projectDirectory, visible?.DeepClone().AsArray(), mediaFile is null ? 0 : Origin, CanvasAspect,
            (int?)preferences["PreviewQuality"] ?? 0), ShowError);
        media.SetVolume((double?)preferences["Volume"] ?? 1);
        media.TransportCompleted += () => PersistWorkspacePosition(PositionSeconds);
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
        if (savedInstanceState?.GetString("workbench.deferredOpen") is { } deferred)
        {
            deferredProjectOpen = (Uri.Parse(deferred)!, (ActivityFlags)savedInstanceState.GetInt("workbench.deferredFlags"));
            main.Post(DrainProjectOpen);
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
    public SpeechReviewStore SpeechReview { get; } = new();
    public JsonObject State => state;
    public JsonObject Settings => preferences;
    public JsonArray Tasks
    {
        get
        {
            var jobs = VideoJobStore.List(activity);
            if (authorizingVideoJob is { } id && jobs.OfType<JsonObject>().FirstOrDefault(job => job.Text("id") == id) is { } checking)
            {
                checking["checkingMedia"] = true;
            }
            return new(analysisTasks.Concat(jobs).OfType<JsonObject>().Select(DisplayTask).Cast<JsonNode?>().ToArray());
        }
    }

    private static JsonObject DisplayTask(JsonObject task)
    {
        var summary = new JsonObject();
        foreach (var (key, value) in task)
        {
            // Retry can carry the complete set of selected intervals. It belongs to the job, not its progress snapshot.
            if (key != "speechOptions")
            {
                summary[key] = value?.DeepClone();
            }
        }
        return summary;
    }
    public double PositionSeconds => mediaFile is null ? media.Position : media.Position - Origin;
    public double DurationSeconds => Math.Max(Math.Max(10, media.Duration - Origin), (state["sceneTracks"]?.AsArray() ?? [])
        .SelectMany(track => track?["clips"]?.AsArray() ?? []).Select(clip => EngineJson.Seconds(clip?["end"])).DefaultIfEmpty(0).Max());
    public bool IsPlaying => media.PlayRequested;
    public PlaybackSpan? TimelineSelection { get; private set; }
    public bool LoopPlayback => ProjectWorkspace.LoopPlayback;
    public bool CanPasteClips => !projectBusy && ReferenceEquals(clipboardCore, core) && clipboardProject == state.Text("id");
    public View Preview => media.View;
    internal Action? CommitSubtitleDrafts { private get; set; }
    internal Action? EnsureSpeechDraftsCommitted { private get; set; }
    public event Action? Changed;
    public event Action? TasksChanged;
    public event Action? PausedPositionChanged
    {
        add => media.PausedPositionChanged += value;
        remove => media.PausedPositionChanged -= value;
    }

    private double MediaSeconds(double seconds) => mediaFile is null ? Math.Clamp(seconds, 0, DurationSeconds) : seconds + Origin;

    public void Seek(double seconds)
    {
        media.Seek(MediaSeconds(seconds));
        PersistWorkspacePosition(media.RequestedPosition - (mediaFile is null ? 0 : Origin));
    }

    public void SetTimelineSelection(PlaybackSpan selection)
    {
        TimelineSelection = selection;
        var start = Math.Max(0, MediaSeconds(selection.Start));
        var end = Math.Min(media.Duration, MediaSeconds(selection.End));
        media.SetTransportSelection(end > start ? new(start, end) : null, selectionRequired: true);
    }

    public void ClearTimelineSelectionAndSeek(double seconds)
    {
        TimelineSelection = null;
        media.SetTransportSelection(null, selectionRequired: false, seekPosition: MediaSeconds(seconds));
        PersistWorkspacePosition(media.RequestedPosition - (mediaFile is null ? 0 : Origin));
    }

    public void ToggleLoopPlayback()
    {
        UpdateProjectWorkspace(ProjectWorkspace with { LoopPlayback = !LoopPlayback }, "loopPlayback");
        media.SetTransportLoop(LoopPlayback);
    }

    public void TogglePlayback()
    {
        StopIsolatedAudio();
        var wasPlaying = media.PlayRequested;
        media.Toggle(TimelineSelection.HasValue);
        if (wasPlaying)
        {
            PersistWorkspacePosition(PositionSeconds);
        }
    }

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
        state["windowId"] = window;
        state["welcome"] = welcome;
        state["hasRecovery"] = File.Exists(DraftFile) && (bool?)session["dirty"] == true;
        state["recentProjects"] = recent.DeepClone();
        state["projectFileAttached"] = projectUri is not null;
        state["projectDisplayName"] = projectUri is null ? null : Path.GetFileNameWithoutExtension(
            recent.OfType<JsonObject>().FirstOrDefault(row => row.Text("uri") == projectUri)?.Text("name"));
        state["projectAccessNeedsRenewal"] = projectAccessNeedsRenewal;
        state["projectRecovered"] = projectRecovered;
        state["projectBusy"] = projectBusy;
        state["settingsTransferring"] = settingsTransferStatus is not null;
        state["settingsTransferStatus"] = settingsTransferStatus;
        state["mediaAttached"] = mediaFile is not null;
        state["mediaDisplayName"] = Path.GetFileName(mediaFile);
        state["mediaDuration"] = media.Duration;
        state["mediaFrameRate"] = mediaFrameRate;
        state["canExportVideo"] = mediaFile is not null && videoIndex.HasValue;
        state["exportResource"] = projectUri ?? DraftFile;
        state["exportRecoveryResource"] = DraftFile;
        state["canSelectMediaStreams"] = mediaFile is not null && mediaStreamCount > 1;
        state["canAuditionSubtitle"] = mediaFile is not null && audioIndex.HasValue;
        state["mediaIssue"] = mediaIssue is null ? null : new JsonObject
        {
            ["message"] = mediaIssue,
            ["kind"] = treeUri is null && projectUri is not null ? "projectFolder" : "relink"
        };
        state["visibleTrackIds"] = visible?.DeepClone();
        SpeechReview.Bind(state);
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
        if (kind is "undo" or "redo")
        {
            CommitSubtitleDrafts?.Invoke();
        }
        if (kind == "applySpeechReview")
        {
            return ApplyTiming(command);
        }
        var value = EngineJson.Object(core.Command(EngineJson.Bytes(command)));
        if (kind == "copyClips" && value["projectId"] is not null)
        {
            clipboardCore = core;
            clipboardProject = value.Text("projectId");
            Changed?.Invoke();
        }
        if (value["tracks"] is not null && !value.Flag("clipEditRejected"))
        {
            if (kind is "saveStyle" or "removeStyle" or "saveEffect" or "removeEffectPreset" or "importStyles")
            {
                state.RefreshLibraryPresets(value);
            }
            else
            {
                state = value;
                dirty = true;
                SaveDraft();
            }
            Refresh();
        }
        return value;
    }

    public JsonObject Query(JsonObject request)
    {
        if ((string?)request["kind"] == "timingAnalysis")
        {
            return currentTimingTask == null ? new() : DisplayTask(currentTimingTask);
        }
        if ((string?)request["kind"] == "assetOperation")
        {
            return AssetOperationState();
        }
        if ((string?)request["kind"] == "karaokePlayback")
        {
            return new JsonObject { ["active"] = media.AuditioningKaraoke };
        }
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
        session["projectName"] = ProjectWorkspaceFileName;
        session["directory"] = projectDirectory;
        session["position"] = media.Position;
        session["mediaFile"] = mediaFile;
        session["visible"] = visible?.DeepClone();
        session["dirty"] = dirty;
        session["projectAccessNeedsRenewal"] = projectAccessNeedsRenewal;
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
        if (deferredProjectOpen is { } pending)
        {
            bundle.PutString("workbench.deferredOpen", pending.Uri.ToString());
            bundle.PutInt("workbench.deferredFlags", (int)pending.Flags);
        }
    }

    internal void OnNewIntent(Intent? intent)
    {
        if (intent?.Action == Intent.ActionView && intent.Data is { } uri)
        {
            deferredProjectOpen = (uri, intent.Flags);
            DrainProjectOpen();
        }
    }

    private void DrainProjectOpen()
    {
        if (disposed || projectBusy || pendingAction is "saveProjectAs" or "reauthorizeProject" || deferredProjectOpen is not { } pending)
        {
            return;
        }
        deferredProjectOpen = null;
        if (!welcome && pending.Uri.ToString() == projectUri)
        {
            if (projectAccessNeedsRenewal)
            {
                Guard(() => RunProjectOperation(() =>
                {
                    documents.Remember(pending.Uri, pending.Flags);
                    return Reauthorize(pending.Uri);
                }));
            }
            else if (treeUri is null)
            {
                OfferProjectFolder();
            }
            return;
        }
        SwitchProject(() =>
        {
            documents.Remember(pending.Uri, pending.Flags);
            return OpenDocument(pending.Uri);
        });
    }

    internal void OnPause()
    {
        effectLibrary?.PausePreview();
        StopIsolatedAudio();
        media.Pause();
        PersistWorkspacePosition(PositionSeconds);
        SaveDraft();
    }

    private void ShowError(Exception error) => ShowError("AegiNext", error);

    private void ShowError(string title, Exception error)
    {
        if (!disposed && !activity.IsFinishing)
        {
            new AlertDialog.Builder(activity).SetTitle(L(title))!.SetMessage(L(error.Message))!.SetPositiveButton(global::Android.Resource.String.Ok, (_, _) => { })!.Show();
        }
    }

    private async void Guard(Func<Task> action, string errorTitle = "AegiNext")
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
            ShowError(errorTitle, error);
        }
    }

    private void SwitchProject(Func<Task> action, bool resume = false)
    {
        Guard(() => RunProjectOperation(async () =>
        {
            if (!welcome)
            {
                CommitSubtitleDrafts?.Invoke();
            }
            if (!resume && (welcome ? session.Flag("dirty") && session["projectUri"] is null : dirty))
            {
                var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var dialog = new AlertDialog.Builder(activity).SetTitle(L("放弃当前工程的未保存修改？"))!
                    .SetNegativeButton(L("取消"), (_, _) => answer.TrySetResult(false))!
                    .SetPositiveButton(L("放弃修改"), (_, _) => answer.TrySetResult(true))!.Create()!;
                dialog.DismissEvent += (_, _) => answer.TrySetResult(false);
                dialog.Show();
                if (!await answer.Task || disposed)
                {
                    return;
                }
            }
            await action();
        }));
    }

    private async Task RunProjectOperation(Func<Task> action)
    {
        if (projectBusy || disposed)
        {
            return;
        }
        projectBusy = true;
        try
        {
            Refresh();
            await action();
        }
        finally
        {
            projectBusy = false;
            if (!disposed)
            {
                Refresh();
                main.Post(DrainProjectOpen);
            }
        }
    }

    public void Dispose()
    {
        disposed = true;
        CommitSubtitleDrafts = null;
        EnsureSpeechDraftsCommitted = null;
        if (workspacePreferencesStore is { } store)
        {
            store.Changed -= WorkspacePreferencesChanged;
        }
        effectLibrary?.Close();
        CancelMediaSelection();
        VideoJobStore.Changed -= OnJobChanged;
        main.RemoveCallbacksAndMessages(null);
        ResetAudioAnalysis();
        ResetTimingAnalysis();
        speechPicker?.TrySetCanceled();
        ClearSpeechInput();
        _ = ReleaseKoumoriAsync(dispose: true);
        imageOperation?.Cancel();
        media.Dispose();
        if (selectedFile is not null && selectedFile != mediaFile)
        {
            File.Delete(selectedFile);
        }
        core.Dispose();
        main.Dispose();
    }

    internal void ReleaseIdleKoumori() => _ = ReleaseKoumoriAsync(dispose: false);

    private async Task ReleaseKoumoriAsync(bool dispose)
    {
        try
        {
            if (dispose)
            {
                await koumori.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                await koumori.ReleaseIdleAsync().ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            global::Android.Util.Log.Warn("AegiNextKoumori", error.Message);
        }
    }
}
