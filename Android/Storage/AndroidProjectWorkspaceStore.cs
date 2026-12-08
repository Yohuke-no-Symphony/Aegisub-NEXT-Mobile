using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Application.Workspace;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class AndroidProjectWorkspaceStore(DocumentStore documents, string root, string identity, string fileName,
    Guid projectId, Uri? tree)
{
    internal const string PLATFORM = "android";
    internal static readonly string[] Fields =
    [
        "loopPlayback", "followPlayback", "position", "trackId", "cueId", "layerId", "timeline", "viewport", "disabledPreviewTrackIds"
    ];

    private static readonly ConcurrentDictionary<string, object> gates = new(StringComparer.Ordinal);
    private readonly string mirrorPath = Path.Combine(root, "project-workspace",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{projectId:N}/{identity}"))), "config.user.json");

    internal bool MirrorWritten { get; private set; }

    internal ProjectWorkspaceState Load(ProjectWorkspaceState seed) => Save(seed, []);

    internal ProjectWorkspaceState Save(ProjectWorkspaceState snapshot, IReadOnlyList<string> fields)
    {
        lock (gates.GetOrAdd(tree?.ToString() ?? mirrorPath, static _ => new()))
        {
            var (local, pending) = ReadLocal();
            var state = ProjectWorkspaceStateStore.Merge(local ?? snapshot, snapshot, fields);
            pending.UnionWith(fields);
            if (tree is null)
            {
                if (local is null)
                {
                    pending.UnionWith(InitialFields(snapshot));
                }
                WriteLocal(state, pending);
                return state;
            }

            try
            {
                var bytes = documents.ReadWorkspaceSidecar(tree);
                var remote = ProjectWorkspaceStateStore.Read(bytes, fileName, projectId, PLATFORM);
                if (remote is null)
                {
                    pending.UnionWith(Fields);
                    remote = local ?? snapshot;
                }
                state = ProjectWorkspaceStateStore.Merge(remote, state, pending);
                WriteLocal(state, pending);
                if (pending.Count > 0)
                {
                    var replacement = ProjectWorkspaceStateStore.Write(bytes, fileName, projectId, state, PLATFORM);
                    if (!bytes.AsSpan().SequenceEqual(replacement))
                    {
                        documents.ReplaceWorkspaceSidecar(tree, bytes, replacement);
                    }
                    WriteLocal(state, []);
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or Java.IO.IOException
                or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException or Java.Lang.UnsupportedOperationException)
            {
                if (local is null && pending.Count == 0)
                {
                    pending.UnionWith(InitialFields(snapshot));
                }
                WriteLocal(state, pending);
                global::Android.Util.Log.Warn("AegiNextWorkspace", error.Message);
            }
            return state;
        }
    }

    private static IEnumerable<string> InitialFields(ProjectWorkspaceState state)
    {
        if (state.Position.HasValue)
        {
            yield return "position";
        }
        if (!state.Timeline.CollapsedTrackIds.IsEmpty || !state.Timeline.ExpandedAnimationClips.IsEmpty ||
            !state.Timeline.CollapsedAnimationRows.IsEmpty)
        {
            yield return "timeline";
        }
        if (!state.DisabledPreviewTrackIds.IsEmpty)
        {
            yield return "disabledPreviewTrackIds";
        }
    }

    private (ProjectWorkspaceState? State, HashSet<string> Pending) ReadLocal()
    {
        if (!File.Exists(mirrorPath))
        {
            return (null, new(StringComparer.Ordinal));
        }
        try
        {
            if (new FileInfo(mirrorPath).Length > ProjectWorkspaceStateStore.MAXIMUM_FILE_BYTES + 8_192 ||
                JsonNode.Parse(File.ReadAllBytes(mirrorPath)) is not JsonObject mirror ||
                mirror["content"] is not JsonObject sidecar)
            {
                throw new InvalidDataException("工程状态副本格式无效。");
            }
            var content = EngineJson.Bytes(sidecar);
            var state = ProjectWorkspaceStateStore.Read(content, fileName, projectId, PLATFORM);
            var pending = ((JsonArray?)mirror["pending"])?.Select(item => item?.ToString())
                .OfType<string>().Intersect(Fields.Append("collapsedTrackIds"), StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            return (state, pending ?? new(StringComparer.Ordinal));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            global::Android.Util.Log.Warn("AegiNextWorkspace", error.Message);
            return (null, new(StringComparer.Ordinal));
        }
    }

    private void WriteLocal(ProjectWorkspaceState state, IEnumerable<string> pending)
    {
        var bytes = ProjectWorkspaceStateStore.Write([], fileName, projectId, state, PLATFORM);
        var mirror = new JsonObject { ["content"] = JsonNode.Parse(bytes), ["pending"] = WorkbenchData.List(pending) };
        DocumentStore.AtomicWrite(mirrorPath, stream => stream.Write(EngineJson.Bytes(mirror)));
        MirrorWritten = true;
    }
}
