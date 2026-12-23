using System.Text.Json;
using AegiNext.Application;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    private ClipClipboardContent? clipClipboard;

    private byte[] CopyMobileClips(JsonElement request)
    {
        var ids = request.GetProperty("ids").EnumerateArray().Select(value => value.GetGuid()).ToHashSet();
        var source = editor.Snapshot;
        if (request.Field("drafts") is { ValueKind: JsonValueKind.Object } drafts)
        {
            var subtitleIds = source.Layers.Where(layer => ids.Contains(layer.Id)).Select(layer => layer.SubtitleId).ToHashSet();
            foreach (var draft in drafts.EnumerateObject())
            {
                var id = Guid.Parse(draft.Name);
                if (!subtitleIds.Contains(id))
                {
                    throw new ArgumentException("正文草稿须属于所选字幕。");
                }
                source = ApplySubtitleDraft(source, id, draft.Value.GetString() ?? string.Empty,
                    request.Field("richDrafts") is { ValueKind: JsonValueKind.Object } rich ? rich.Field(draft.Name) : default);
            }
        }
        var captured = ProjectEditingOperations.CaptureClips(source, ids, request.RequiredId("id"),
            request.OptionalId("trackId"));
        clipClipboard = captured;
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("projectId", captured.SourceProjectId);
            writer.WriteEndObject();
        });
    }

    private byte[] PasteMobileClips(JsonElement request)
    {
        var clipboard = clipClipboard ?? throw new InvalidOperationException("片段剪贴板为空。");
        // Load the library before committing so an invalid library cannot hide a successful edit.
        var library = ReadLibrary();
        var result = editor.PasteClips(clipboard, request.RequiredTime("time"), request.OptionalId("trackId"));
        return EngineSnapshot.State(editor, library, result);
    }
}
