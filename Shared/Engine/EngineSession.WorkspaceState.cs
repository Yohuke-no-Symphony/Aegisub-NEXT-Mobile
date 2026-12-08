using System.Text.Json;
using AegiNext.Application.Workspace;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private bool workspaceStateMigrated;

    private byte[] ReadProjectWorkspaceState(JsonElement request)
    {
        var projectId = request.RequiredId("projectId");
        var state = ProjectWorkspaceStateStore.Read(WorkspaceContent(request), request.RequiredString("fileName"),
            projectId, request.OptionalString("platform") ?? "ios");
        var legacy = editor.Snapshot.Id == projectId
            ? new ProjectWorkspaceState { Timeline = editor.Snapshot.TimelineViewState } : null;
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WritePropertyName("state");
            ProjectWorkspaceStateStore.WriteState(writer, state);
            writer.WritePropertyName("legacyState");
            ProjectWorkspaceStateStore.WriteState(writer, legacy);
            writer.WriteEndObject();
        });
    }

    private byte[] WriteProjectWorkspaceState(JsonElement request)
    {
        var fileName = request.RequiredString("fileName");
        var projectId = request.RequiredId("projectId");
        var platform = request.OptionalString("platform") ?? "ios";
        var existing = WorkspaceContent(request);
        var state = ProjectWorkspaceStateStore.ParseState(request.Field("state"));
        if (request.Field("fields") is { ValueKind: JsonValueKind.Array } fields)
        {
            var baseline = ProjectWorkspaceStateStore.Read(existing, fileName, projectId, platform) ??
                new ProjectWorkspaceState { Timeline = editor.Snapshot.Id == projectId ? editor.Snapshot.TimelineViewState : new() };
            state = ProjectWorkspaceStateStore.Merge(baseline, state, fields.EnumerateArray().Select(field =>
                field.GetString() ?? throw new InvalidDataException("Missing project workspace field.")));
        }

        var content = ProjectWorkspaceStateStore.Write(existing, fileName, projectId, state, platform);
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteBase64String("content", content);
            writer.WriteEndObject();
        });
    }

    private byte[] MarkProjectWorkspaceStateMigrated(JsonElement request)
    {
        if (editor.Snapshot.Id == request.RequiredId("projectId"))
        {
            workspaceStateMigrated = true;
        }

        return "{}"u8.ToArray();
    }

    private ProjectDocument WithoutMigratedWorkspaceState(ProjectDocument document) =>
        workspaceStateMigrated && (!document.TimelineViewState.CollapsedTrackIds.IsEmpty ||
            !document.TimelineViewState.ExpandedAnimationClips.IsEmpty || !document.TimelineViewState.CollapsedAnimationRows.IsEmpty)
            ? document with { TimelineViewState = new() } : document;

    private static byte[] WorkspaceContent(JsonElement request) =>
        request.Field("content") is { ValueKind: JsonValueKind.String } content ? content.GetBytesFromBase64() : [];
}
