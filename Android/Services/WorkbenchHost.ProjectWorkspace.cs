using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Application.Workspace;
using AegiNext.Core.Timing;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private AndroidProjectWorkspaceStore? projectWorkspaceStore;
    private Task workspaceWrites = Task.CompletedTask;
    private bool projectWorkspaceLoaded;
    private string? ProjectWorkspaceFileName { get; set; }

    public ProjectWorkspaceState ProjectWorkspace { get; private set; } = new();
    public long ProjectWorkspaceGeneration { get; private set; }

    private void ResetProjectWorkspace()
    {
        TimelineSelection = null;
        ProjectWorkspace = new();
        projectWorkspaceLoaded = false;
        projectWorkspaceStore = null;
        ProjectWorkspaceFileName = null;
        media.SetTransportLoop(false);
        ProjectWorkspaceGeneration++;
    }

    private AndroidProjectWorkspaceStore? CreateProjectWorkspaceStore(string? name)
    {
        if (!Guid.TryParse(state.Text("id"), out var id) || id == Guid.Empty)
        {
            return null;
        }
        var identity = projectUri ?? projectDirectory;
        return new(documents, root, identity, name ?? "draft.aeginext", id, treeUri is null ? null : Uri.Parse(treeUri));
    }

    private async Task LoadProjectWorkspace(string? name, double? fallbackPosition = null, JsonArray? fallbackVisible = null)
    {
        var generation = documentGeneration;
        ProjectWorkspaceFileName = name;
        var store = CreateProjectWorkspaceStore(name);
        projectWorkspaceStore = store;
        if (store is null)
        {
            return;
        }
        var seed = ProjectWorkspace;
        if (!projectWorkspaceLoaded)
        {
            var request = new JsonObject
            {
                ["kind"] = "readProjectWorkspaceState", ["projectId"] = state.Text("id"),
                ["platform"] = AndroidProjectWorkspaceStore.PLATFORM, ["fileName"] = name ?? "draft.aeginext"
            };
            using var response = JsonDocument.Parse(core.Query(EngineJson.Bytes(request)));
            if (response.RootElement.TryGetProperty("legacyState", out var legacy) && legacy.ValueKind == JsonValueKind.Object)
            {
                seed = ProjectWorkspaceStateStore.ParseState(legacy);
            }
            seed = seed with
            {
                Position = fallbackPosition is { } position ? WorkspaceTime(position - (state["media"] is null ? 0 : Origin)) : null,
                DisabledPreviewTrackIds = DisabledTracks(fallbackVisible)
            };
        }

        ProjectWorkspaceState next;
        try
        {
            await workspaceWrites;
            next = await Task.Run(() => store.Load(seed));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            global::Android.Util.Log.Warn("AegiNextWorkspace", error.Message);
            next = seed;
        }
        if (disposed || documentGeneration != generation || !ReferenceEquals(projectWorkspaceStore, store))
        {
            return;
        }
        ProjectWorkspace = next;
        projectWorkspaceLoaded = true;
        visible = next.DisabledPreviewTrackIds.IsEmpty ? null :
            WorkbenchData.List(state.Rows("sceneTracks").Where(track => !next.DisabledPreviewTrackIds.Contains(AsId(track.Text("id")) ?? Guid.Empty))
                .Select(track => track.Text("id")));
        media.SetTransportLoop(next.LoopPlayback);
        ProjectWorkspaceGeneration++;
        MarkWorkspaceMigratedIfDurable();
    }

    private void MarkWorkspaceMigratedIfDurable()
    {
        if (projectWorkspaceStore?.MirrorWritten == true)
        {
            core.Command(EngineJson.Bytes(new JsonObject
            {
                ["kind"] = "markProjectWorkspaceStateMigrated", ["projectId"] = state.Text("id")
            }));
        }
    }

    private double? WorkspaceMediaPosition => ProjectWorkspace.Position is { } time
        ? (double)time.Numerator / time.Denominator + (state["media"] is null ? 0 : Origin) : null;

    private static Guid? AsId(string? value) => Guid.TryParse(value, out var id) && id != Guid.Empty ? id : null;

    private static MediaTime WorkspaceTime(double seconds)
    {
        var stamp = EditingTimestamp.FromSeconds(seconds);
        return new(stamp.Numerator, stamp.Denominator);
    }

    private ImmutableArray<Guid> DisabledTracks(JsonArray? enabled)
    {
        if (enabled is null)
        {
            return [];
        }
        var ids = enabled.Select(value => value?.ToString()).ToHashSet(StringComparer.Ordinal);
        return [.. state.Rows("sceneTracks").Select(track => track.Text("id")).Where(id => !ids.Contains(id))
            .Select(AsId).OfType<Guid>().Distinct().Order()];
    }

    private void UpdateProjectWorkspace(ProjectWorkspaceState next, params string[] fields)
    {
        if (!projectWorkspaceLoaded || welcome || ProjectWorkspace == next)
        {
            return;
        }
        ProjectWorkspace = next;
        SaveProjectWorkspace(next, fields);
    }

    private void SaveProjectWorkspace(ProjectWorkspaceState next, string[] fields)
    {
        if (projectWorkspaceStore is not { } store)
        {
            return;
        }
        workspaceWrites = WriteProjectWorkspace(workspaceWrites, store, next, fields);
    }

    private static async Task WriteProjectWorkspace(Task previous, AndroidProjectWorkspaceStore store, ProjectWorkspaceState snapshot, string[] fields)
    {
        try
        {
            await previous.ConfigureAwait(false);
            await Task.Run(() => store.Save(snapshot, fields)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            global::Android.Util.Log.Warn("AegiNextWorkspace", error.Message);
        }
    }

    private void PersistWorkspacePosition(double seconds)
    {
        if (double.IsFinite(seconds))
        {
            UpdateProjectWorkspace(ProjectWorkspace with { Position = WorkspaceTime(seconds) }, "position");
        }
    }

    public void SetWorkspaceSelection(string? track, string? cue, string? layer)
    {
        var trackId = AsId(track);
        var cueId = AsId(cue);
        var layerId = AsId(layer);
        var fields = new List<string>(3);
        if (ProjectWorkspace.TrackId != trackId)
        {
            fields.Add("trackId");
        }
        if (ProjectWorkspace.CueId != cueId)
        {
            fields.Add("cueId");
        }
        if (ProjectWorkspace.LayerId != layerId)
        {
            fields.Add("layerId");
        }
        if (fields.Count > 0)
        {
            UpdateProjectWorkspace(ProjectWorkspace with { TrackId = trackId, CueId = cueId, LayerId = layerId }, [.. fields]);
        }
    }

    public void SetWorkspaceFollow(bool follow) => UpdateProjectWorkspace(ProjectWorkspace with { FollowPlayback = follow }, "followPlayback");

    public void SetWorkspaceViewport(WorkspaceTimelineViewport viewport) =>
        UpdateProjectWorkspace(ProjectWorkspace with { Viewport = viewport }, "viewport");

    public void SetWorkspaceCollapsed(IEnumerable<string> ids)
    {
        ImmutableArray<Guid> collapsed = [.. ids.Select(AsId).OfType<Guid>().Distinct().Order()];
        if (!ProjectWorkspace.Timeline.CollapsedTrackIds.SequenceEqual(collapsed))
        {
            UpdateProjectWorkspace(ProjectWorkspace with
            {
                Timeline = ProjectWorkspace.Timeline with { CollapsedTrackIds = collapsed }
            }, "collapsedTrackIds");
        }
    }

    private void AdoptWorkspaceAfterSaveAs(string name)
    {
        ProjectWorkspaceFileName = name;
        projectWorkspaceStore = CreateProjectWorkspaceStore(name);
        SaveProjectWorkspace(ProjectWorkspace, AndroidProjectWorkspaceStore.Fields);
    }
}
