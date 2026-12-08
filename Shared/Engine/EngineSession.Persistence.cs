using System.Text.Json;
using AegiNext.Application;

namespace AegiNext.Mobile.Engine;

internal sealed partial class EngineSession
{
    internal byte[] OverwriteDocument(string path, Action<byte[]> write)
    {
        ValidateSavePath(path, true);
        var before = editor.Snapshot;
        var snapshot = WithoutMigratedWorkspaceState(
            ProjectResources.NormalizeMediaReferences(before, Path.GetDirectoryName(path)!));
        var library = ReadLibrary();
        write(ProjectStore.Serialize(snapshot));
        editor.MarkSaved(before, snapshot);
        return EngineSnapshot.State(editor, library);
    }

    private void SaveProjectAt(JsonElement request)
    {
        var path = request.RequiredString("path");
        var sourceDirectory = request.OptionalString("sourceDirectory");
        var overwrite = request.OptionalBool("overwrite") == true;
        ValidateSavePath(path, overwrite);
        if (sourceDirectory is not null && !Path.IsPathFullyQualified(sourceDirectory))
        {
            throw new InvalidDataException("The project resource directory must be absolute.");
        }

        SaveProjectAtAsync(Path.GetFullPath(path), sourceDirectory, overwrite)
            .GetAwaiter().GetResult();
    }

    private static void ValidateSavePath(string path, bool overwrite)
    {
        var extension = Path.GetExtension(path);
        if (!Path.IsPathFullyQualified(path) ||
            !(string.Equals(extension, ".aeginext", StringComparison.OrdinalIgnoreCase) ||
                overwrite && string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("The destination must be an absolute project file path.");
        }
    }

    private async Task SaveProjectAtAsync(string path, string? sourceDirectory, bool overwrite)
    {
        var before = editor.Snapshot;
        var destinationDirectory = Path.GetDirectoryName(path)!;
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory ?? destinationDirectory));
        var relocated = !string.Equals(source, Path.TrimEndingDirectorySeparator(destinationDirectory), StringComparison.Ordinal);
        await using var resources = relocated
            ? await ProjectResources.PrepareRebaseAsync(before, source, destinationDirectory).ConfigureAwait(false)
            : null;
        var snapshot = WithoutMigratedWorkspaceState(
            resources?.Snapshot ?? ProjectResources.NormalizeMediaReferences(before, destinationDirectory));
        if (resources is not null)
        {
            await resources.CommitAsync().ConfigureAwait(false);
        }

        if (overwrite)
        {
            await ProjectStore.SaveAsync(snapshot, path).ConfigureAwait(false);
        }
        else
        {
            await ProjectStore.CreateAsync(snapshot, path).ConfigureAwait(false);
        }

        resources?.Accept();
        if (relocated)
        {
            editor.AcceptRelocatedSave(before, snapshot, before, snapshot);
        }
        else
        {
            editor.MarkSaved(before, snapshot);
        }
    }
}
