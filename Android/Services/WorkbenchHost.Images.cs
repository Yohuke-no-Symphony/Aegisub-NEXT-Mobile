using System.Text.Json.Nodes;
using Android.Content;
using AegiNext.Mobile.Engine;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private static readonly SemaphoreSlim imagePlacement = new(1);
    private CancellationTokenSource? imageOperation;
    private int imageOperationGeneration = -1;
    private string? imageOperationAction;
    private string? imageOperationFailure;

    private JsonObject AssetOperationState()
    {
        if (documentGeneration != imageOperationGeneration)
        {
            return new();
        }
        return new()
        {
            ["action"] = imageOperationAction,
            ["busy"] = imageOperation is not null,
            ["cancelling"] = imageOperation?.IsCancellationRequested == true,
            ["failure"] = imageOperationFailure
        };
    }

    private void CancelAssetOperation()
    {
        if (documentGeneration == imageOperationGeneration && imageOperation is { IsCancellationRequested: false } operation)
        {
            operation.Cancel();
            Changed?.Invoke();
        }
    }

    private async Task EditImages(string action, IReadOnlyList<Uri> uris, JsonObject options, ActivityFlags flags)
    {
        if (imageOperation is not null || projectBusy || disposed || state.Text("id") != options.Text("imageTarget"))
        {
            DrainProjectOpen();
            return;
        }
        using var operation = new CancellationTokenSource();
        var token = operation.Token;
        var generation = documentGeneration;
        var copy = action == "importImages" && options.Flag("copy", state["assetLibrary"].Flag("copy", true));
        imageOperation = operation;
        imageOperationAction = action;
        imageOperationGeneration = generation;
        imageOperationFailure = null;
        var placementLocked = false;
        try
        {
            Changed?.Invoke();
            var bytes = core.Save();
            var destination = projectDirectory;
            var tree = treeUri is null ? null : Uri.Parse(treeUri);
            var reservedPaths = state["assetLibrary"].Rows("images")
                .Select(image => ImagePath(image, destination)).OfType<string>().ToHashSet(StringComparer.Ordinal);
            using var staged = new ImageAssetStaging(root);
            using var preparation = new MobileEngineSession();
            if (!copy)
            {
                await imagePlacement.WaitAsync(token);
                placementLocked = true;
            }
            await Task.Run(async () =>
            {
                var request = options.DeepClone().AsObject();
                request["kind"] = action == "importImages" ? "prepareImageImport" : "prepareImageRelink";
                request["projectDirectory"] = destination;
                var paths = new JsonArray();
                foreach (var uri in uris)
                {
                    token.ThrowIfCancellationRequested();
                    documents.Remember(uri, flags);
                    var input = staged.Next(documents.Name(uri));
                    await documents.CopyImageToStage(uri, input, token);
                    if (!copy)
                    {
                        var projectPath = documents.ProjectAssetPath(uri, tree, destination);
                        input = await staged.PlaceLinkedInput(input, projectPath, documents.DirectoryFor(uri), reservedPaths, token);
                    }
                    paths.Add(input);
                }
                request["files"] = paths;
                token.ThrowIfCancellationRequested();
                preparation.Open(bytes);
                preparation.Query(EngineJson.Bytes(request));
            }, token);
            token.ThrowIfCancellationRequested();
            if (generation != documentGeneration || disposed || welcome || projectBusy)
            {
                return;
            }
            state = EngineJson.Object(core.CommitResources(preparation));
            staged.Accept();
            dirty = true;
            SaveDraft();
            Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested && documentGeneration == generation && !disposed)
            {
                imageOperationFailure = error.GetBaseException().Message;
            }
        }
        finally
        {
            if (placementLocked)
            {
                imagePlacement.Release();
            }
            imageOperation = null;
            if (!disposed)
            {
                Changed?.Invoke();
                DrainProjectOpen();
            }
        }
    }

    private static string? ImagePath(JsonObject image, string directory)
    {
        var relative = image.Text("relativePath");
        return relative.Length == 0 ? (string?)image["externalPath"] : Path.GetFullPath(relative, directory);
    }
}
