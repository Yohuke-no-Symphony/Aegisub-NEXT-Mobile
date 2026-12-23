using Android.App;
using Android.Content;
using Android.Provider;
using Android.Widget;
using AegiNext.Mobile.Engine;
using System.Text;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private void Pick(string action, JsonObject options, bool folder = false, string? create = null, bool many = false,
        string? mimeType = null, bool persist = true)
    {
        var images = action is "importImages" or "relinkImage";
        if (images)
        {
            if (imageOperation is not null || projectBusy)
            {
                return;
            }
            options["imageTarget"] = state.Text("id");
        }
        var intent = new Intent(folder ? Intent.ActionOpenDocumentTree : create is null ? Intent.ActionOpenDocument : Intent.ActionCreateDocument);
        if (!folder)
        {
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType(mimeType ?? (images ? "image/*" : create is null ? "*/*" :
                action == "taskSave" ? "video/mp4" : "application/octet-stream"));
            if (images)
            {
                intent.PutExtra(Intent.ExtraMimeTypes, new[] { "image/png", "image/jpeg", "image/gif", "image/bmp", "image/webp", "image/x-ms-bmp" });
            }
            intent.PutExtra(Intent.ExtraAllowMultiple, many);
            if (create is not null)
            {
                intent.PutExtra(Intent.ExtraTitle, create);
            }
        }
        else if (action == "authorizeDirectory" && projectUri is { } currentProject
            && Uri.Parse(currentProject) is { } projectDocument && DocumentsContract.IsDocumentUri(activity, projectDocument))
        {
            intent.PutExtra(DocumentsContract.ExtraInitialUri, projectDocument);
        }
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        if (persist)
        {
            intent.AddFlags(ActivityFlags.GrantPersistableUriPermission);
        }
        pendingAction = action;
        pendingOptions = options;
        try
        {
            activity.StartActivityForResult(intent, PICK_DOCUMENT);
        }
        catch
        {
            pendingAction = null;
            pendingOptions = new();
            throw;
        }
    }

    internal void OnActivityResult(int requestCode, Result resultCode, Intent? intent)
    {
        if (requestCode != PICK_DOCUMENT || pendingAction is not { } action)
        {
            return;
        }
        var options = pendingOptions;
        pendingAction = null;
        pendingOptions = new();
        if (action == "speechModel")
        {
            speechPicker?.TrySetResult(resultCode == Result.Ok && intent != null ? PickedDocuments(intent) : []);
            DrainProjectOpen();
            return;
        }
        if (action is "effectLibraryImport" or "effectLibraryExport" or "voiceSample")
        {
            var result = resultCode == Result.Ok ? intent : null;
            FinishEffectLibraryPicker(action, options, result is null ? [] : PickedDocuments(result));
            return;
        }
        if (resultCode != Result.Ok || intent is null)
        {
            if (action == "exportSubtitles")
            {
                File.Delete(Path.Combine(Path.GetDirectoryName(SessionFile)!, "subtitle-export.txt"));
            }
            DrainProjectOpen();
            return;
        }
        var uris = PickedDocuments(intent);
        if (uris.Count == 0)
        {
            DrainProjectOpen();
            return;
        }
        if (action is "importImages" or "relinkImage")
        {
            _ = EditImages(action, uris, options, intent.Flags);
            return;
        }
        Guard(async () =>
        {
            foreach (var uri in uris)
            {
                documents.Remember(uri, intent.Flags);
            }
            var first = uris[0];
            switch (action)
            {
                case "openProject": SwitchProject(() => OpenDocument(first)); break;
                case "reauthorizeProject": await RunProjectOperation(() => Reauthorize(first)); break;
                case "authorizeDirectory": await RunProjectOperation(() => AuthorizeDirectory(first)); break;
                case "saveProjectAs": await RunProjectOperation(() => SaveAs(first)); break;
                case "openMedia": await ChooseMedia(first); break;
                case "importSubtitles": await ImportSubtitles(first, options); break;
                case "mergeProjects": await ReviewProjectMerge(uris, options); break;
                case "mergeAuthorizeFolder": mergePanel?.AddFolder?.Invoke(first); break;
                case "exportSubtitles":
                    var exportFile = Path.Combine(Path.GetDirectoryName(SessionFile)!, "subtitle-export.txt");
                    if (options["text"]?.GetValue<string>() is { } legacyText)
                    {
                        documents.Write(first, destination => destination.Write(Encoding.UTF8.GetBytes(legacyText)));
                        break;
                    }
                    using (var input = File.OpenRead(exportFile))
                    {
                        documents.Write(first, input.CopyTo);
                    }
                    File.Delete(exportFile);
                    break;
                case "importSettings": case "exportSettings": await TransferSettings(action, first); break;
                case "taskSave": await SaveVideo(first, options); break;
                case "taskRelink": await RelinkJob(first, options); break;
            }
        }, action switch
        {
            "importSettings" or "exportSettings" => "设置传输失败",
            "taskRelink" => "无法恢复压制",
            _ => "AegiNext"
        });
    }

    private static List<Uri> PickedDocuments(Intent intent)
    {
        var uris = new List<Uri>();
        if (intent.ClipData is { } clip)
        {
            for (var index = 0; index < clip.ItemCount; index++)
            {
                if (clip.GetItemAt(index)?.Uri is { } item)
                {
                    uris.Add(item);
                }
            }
        }
        else if (intent.Data is { } uri)
        {
            uris.Add(uri);
        }
        return uris;
    }

    private async Task ReviewProjectMerge(IReadOnlyList<Uri> uris, JsonObject options)
    {
        var generation = documentGeneration;
        var panel = new ProjectMergePanel(new(activity, this));
        mergePanel = panel;
        try
        {
            var names = uris.Select(documents.Name).ToArray();
            await panel.Show(names, folder => documents.Name(DocumentStore.TreeRoot(folder)),
                () => Pick("mergeAuthorizeFolder", new(), folder: true), async () =>
                {
                    if (generation != documentGeneration || disposed)
                    {
                        throw new IOException("目标工程已切换。");
                    }
                    await MergeProjectResources(uris, options);
                });
        }
        finally
        {
            if (ReferenceEquals(mergePanel, panel))
            {
                mergePanel = null;
            }
        }
    }

    private void ChangeDocument(MobileEngineSession next, string directory, string? uri, string? tree, bool unsaved)
    {
        imageOperation?.Cancel();
        documentGeneration++;
        CancelMediaSelection();
        ResetAudioAnalysis();
        ResetTimingAnalysis();
        PersistWorkspacePosition(PositionSeconds);
        media.Load(null, 0, 0);
        ResetProjectWorkspace();
        if (selectedFile is not null && selectedFile != mediaFile)
        {
            File.Delete(selectedFile);
        }
        core.Dispose();
        core = next;
        clipboardCore = null;
        clipboardProject = null;
        mediaFile = null;
        selectedFile = null;
        videoIndex = null;
        audioIndex = null;
        mediaStreamCount = 0;
        mediaFrameRate = 0;
        mediaIssue = null;
        projectAccessNeedsRenewal = false;
        projectRecovered = false;
        visible = null;
        welcome = false;
        dirty = unsaved;
        projectDirectory = directory;
        projectUri = uri;
        treeUri = tree;
        state = Query(new() { ["kind"] = "state" });
    }

    private async Task CreateDocument()
    {
        ChangeDocument(new(), Directory.CreateDirectory(Path.Combine(root, "projects", Guid.NewGuid().ToString("N"))).FullName, null, null, false);
        await LoadProjectWorkspace(null);
        SaveDraft();
        Refresh();
    }

    private async Task OpenDocument(Uri uri, bool useCachedCopy = false, double? restorePosition = null)
    {
        var previous = recent.FirstOrDefault(row => (string?)row?["uri"] == uri.ToString());
        var previousName = (string?)previous?["name"];
        var cached = false;
        string path;
        try
        {
            path = await Task.Run(() => documents.LocalCopy(uri));
        }
        catch (Exception error) when (useCachedCopy && previousName is not null &&
            previousName == Path.GetFileName(previousName) &&
            error is Java.Lang.SecurityException or Java.IO.FileNotFoundException or IOException &&
            File.Exists(Path.Combine(documents.DirectoryFor(uri), previousName)))
        {
            path = Path.Combine(documents.DirectoryFor(uri), previousName);
            cached = true;
        }
        var next = new MobileEngineSession();
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            next.Open(bytes);
            var savedTree = cached ? null : (string?)previous?["tree"]
                ?? await Task.Run(() => documents.ParentGrant(uri, Path.GetFileName(path))?.ToString());
            if (savedTree is not null)
            {
                try
                {
                    await Task.Run(() => documents.PullResources(Uri.Parse(savedTree)!, Path.GetDirectoryName(path)!, bytes));
                }
                catch (Java.Lang.SecurityException)
                {
                    savedTree = null;
                }
            }
            ChangeDocument(next, Path.GetDirectoryName(path)!, uri.ToString(), savedTree, false);
        }
        catch
        {
            if (!ReferenceEquals(next, core))
            {
                next.Dispose();
            }
            throw;
        }
        projectAccessNeedsRenewal = cached;
        await LoadProjectWorkspace(Path.GetFileName(path));
        AddRecent(uri, Path.GetFileName(path));
        SaveDraft();
        Refresh();
        var firstSubtitle = state.Rows("tracks").FirstOrDefault().Rows("cues").FirstOrDefault();
        var initialPosition = state["media"] is null ? 0 : EngineJson.Seconds(firstSubtitle?["start"]) + Origin;
        await RestoreMedia(null, WorkspaceMediaPosition ?? restorePosition ?? initialPosition);
        if (cached)
        {
            if (await Confirm("重新授权工程", "已打开上次保存的工程副本。现在选择原文件以恢复写入权限？"))
            {
                Pick("reauthorizeProject", new());
            }
        }
        else if (treeUri is null && deferredProjectOpen is null)
        {
            OfferProjectFolder();
        }
    }

    private void OfferProjectFolder()
    {
        new AlertDialog.Builder(activity).SetTitle(L("授权工程文件夹？"))!.SetMessage(L("选择工程所在的文件夹，以便读取引用的视频、图片和字体。"))!
            .SetNegativeButton(L("稍后"), (_, _) => { })!.SetPositiveButton(L("选择文件夹"), (_, _) => Pick("authorizeDirectory", new(), folder: true))!.Show();
    }

    private void RestoreDraft()
    {
        var next = new MobileEngineSession();
        next.Open(File.ReadAllBytes(DraftFile));
        var lastMedia = (string?)session["mediaFile"];
        var lastTime = (double?)session["position"] ?? 0;
        ChangeDocument(next, (string?)session["directory"] ?? projectDirectory, (string?)session["projectUri"], (string?)session["treeUri"], (bool?)session["dirty"] ?? true);
        var fallbackVisible = session["visible"]?.DeepClone().AsArray();
        projectAccessNeedsRenewal = (bool?)session["projectAccessNeedsRenewal"] == true;
        projectRecovered = dirty;
        Guard(async () =>
        {
            var name = projectUri is null ? null : (string?)session["projectName"] ??
                Directory.EnumerateFiles(projectDirectory, "*.aeginext").Select(Path.GetFileName).FirstOrDefault();
            await LoadProjectWorkspace(name, lastTime, fallbackVisible);
            Refresh();
            await RestoreMedia(lastMedia, WorkspaceMediaPosition ?? lastTime);
        });
    }

    private void AddRecent(Uri uri, string? name = null)
    {
        var uriText = uri.ToString();
        var previous = recent.FirstOrDefault(row => (string?)row?["uri"] == uriText);
        var directoryName = (string?)previous?["directoryName"];
        if (treeUri is not null)
        {
            try
            {
                directoryName = documents.Name(DocumentStore.TreeRoot(Uri.Parse(treeUri)!));
            }
            catch (Exception error) when (error is Java.Lang.SecurityException or Java.IO.FileNotFoundException or IOException)
            {
            }
        }
        RemoveRecent(uriText!, false);
        recent.Insert(0, new JsonObject
        {
            ["name"] = name ?? documents.Name(uri), ["uri"] = uriText, ["tree"] = treeUri, ["directoryName"] = directoryName
        });
        while (recent.Count > 20)
        {
            recent.RemoveAt(recent.Count - 1);
        }
        WriteRecent();
    }

    private void RemoveRecent(string uri, bool save)
    {
        var existing = recent.FirstOrDefault(row => (string?)row?["uri"] == uri);
        if (existing is not null)
        {
            recent.Remove(existing);
        }
        if (save)
        {
            WriteRecent();
            Refresh();
        }
    }

    private void WriteRecent() => DocumentStore.AtomicWrite(RecentFile, stream => stream.Write(EngineJson.Bytes(recent)));

    private async Task Reauthorize(Uri document)
    {
        using var candidate = new MobileEngineSession();
        var path = await Task.Run(() => documents.LocalCopy(document));
        var other = EngineJson.Object(candidate.Open(await File.ReadAllBytesAsync(path)));
        if ((string?)other["id"] != (string?)state["id"])
        {
            throw new IOException("请选择当前工程的原文件。");
        }
        projectUri = document.ToString();
        projectAccessNeedsRenewal = false;
        AdoptWorkspaceAfterSaveAs(Path.GetFileName(path));
        await LoadProjectWorkspace(Path.GetFileName(path));
        AddRecent(document);
        SaveDraft();
        Refresh();
    }

    private async Task AuthorizeDirectory(Uri folder)
    {
        if (projectUri is null)
        {
            throw new IOException("请先保存或打开工程文件。");
        }
        var document = Uri.Parse(projectUri)!;
        var generation = documentGeneration;
        var directory = projectDirectory;
        var bytes = core.Save();
        await Task.Run(() =>
        {
            if (documents.ProjectInFolder(folder, document, documents.Name(document)) is null)
            {
                throw new IOException("请选择当前工程文件所在的文件夹。");
            }
            documents.PullResources(folder, directory, bytes);
        });
        if (generation != documentGeneration || disposed)
        {
            return;
        }
        treeUri = folder.ToString();
        await LoadProjectWorkspace(documents.Name(document));
        AddRecent(document);
        SaveDraft();
        Refresh();
        await RestoreMedia(mediaFile, WorkspaceMediaPosition ?? media.Position);
    }

    private void SaveDocument()
    {
        if (projectUri is null)
        {
            Pick("saveProjectAs", new(), folder: true);
            return;
        }
        if (projectAccessNeedsRenewal)
        {
            Pick("reauthorizeProject", new());
            return;
        }
        var uri = Uri.Parse(projectUri)!;
        if (activity.CheckUriPermission(uri, Android.OS.Process.MyPid(), Android.OS.Process.MyUid(), ActivityFlags.GrantWriteUriPermission)
            != global::Android.Content.PM.Permission.Granted)
        {
            projectAccessNeedsRenewal = true;
            SaveDraft();
            Refresh();
            Pick("reauthorizeProject", new());
            return;
        }
        var path = Path.Combine(projectDirectory, documents.Name(uri));
        var updated = core.OverwriteDocument(path, bytes =>
        {
            if (treeUri is not null)
            {
                documents.WriteWithResources(Uri.Parse(treeUri)!, projectDirectory, bytes, () => WriteProject(uri, bytes, path));
                return;
            }
            if (DocumentStore.RelativeResources(bytes)
                .Except(File.Exists(path) ? DocumentStore.RelativeResources(File.ReadAllBytes(path)) : [], StringComparer.Ordinal)
                .Any(relative => File.Exists(Path.Combine(projectDirectory, relative))))
            {
                throw new IOException("请先授权工程文件夹，以写入工程素材。");
            }
            WriteProject(uri, bytes, path);
        });
        state = EngineJson.Object(updated);
        dirty = false;
        projectRecovered = false;
        SaveDraft();
        Refresh();
    }

    private void WriteProject(Uri uri, byte[] bytes, string local)
    {
        using var prior = activity.ContentResolver!.OpenInputStream(uri);
        using var backup = new MemoryStream();
        prior?.CopyTo(backup);
        prior?.Close();
        try
        {
            documents.Write(uri, stream => stream.Write(bytes));
        }
        catch (Exception writeError)
        {
            try
            {
                documents.Write(uri, stream => stream.Write(backup.GetBuffer(), 0, (int)backup.Length));
            }
            catch (Exception restoreError)
            {
                throw new IOException("写回工程失败。草稿保存在本机。", new System.AggregateException(writeError, restoreError));
            }
            throw;
        }
        DocumentStore.AtomicWrite(local, stream => stream.Write(bytes));
    }

    private async Task SaveAs(Uri tree)
    {
        var generation = documentGeneration;
        var name = await Prompt("另存为", "工程文件名", projectUri is null ? L("字幕工程") + ".aeginext" : documents.Name(Uri.Parse(projectUri)!));
        if (string.IsNullOrWhiteSpace(name) || generation != documentGeneration || disposed)
        {
            return;
        }
        if (name != Path.GetFileName(name) || name is "." or "..")
        {
            throw new IOException("文件名无效。");
        }
        if (!name.EndsWith(".aeginext", StringComparison.OrdinalIgnoreCase))
        {
            name += ".aeginext";
        }
        PersistWorkspacePosition(PositionSeconds);
        var parent = DocumentStore.TreeRoot(tree);
        if (documents.Child(tree, parent, name) is not null)
        {
            throw new IOException("目标文件已存在，请选择其他名称。");
        }
        var target = DocumentsContract.CreateDocument(activity.ContentResolver!, parent, "application/json", name) ?? throw new IOException("无法新建工程文件。");
        var directory = documents.DirectoryFor(target);
        var path = Path.Combine(directory, documents.Name(target));
        try
        {
            using var prepare = new MobileEngineSession();
            prepare.Open(core.Save());
            var request = new JsonObject { ["kind"] = "saveProject", ["path"] = path, ["sourceDirectory"] = projectDirectory, ["overwrite"] = false };
            prepare.Command(EngineJson.Bytes(request));
            var bytes = prepare.Save();
            documents.WriteWithResources(tree, directory, bytes, () =>
            {
                documents.Write(target, output => output.Write(bytes));
                request["overwrite"] = true;
                state = EngineJson.Object(core.Command(EngineJson.Bytes(request)));
            });
        }
        catch
        {
            DocumentsContract.DeleteDocument(activity.ContentResolver!, target);
            throw;
        }
        projectDirectory = directory;
        projectUri = target.ToString();
        treeUri = tree.ToString();
        AdoptWorkspaceAfterSaveAs(name);
        dirty = false;
        projectRecovered = false;
        projectAccessNeedsRenewal = false;
        AddRecent(target);
        SaveDraft();
        Refresh();
    }

    private Task<string?> Prompt(string title, string message, string suggestion)
    {
        var result = new TaskCompletionSource<string?>();
        var editor = new EditText(activity) { Text = suggestion };
        editor.SetSingleLine(true);
        var dialog = new AlertDialog.Builder(activity).SetTitle(L(title))!.SetMessage(L(message))!.SetView(editor)!
            .SetNegativeButton(L("取消"), (_, _) => result.TrySetResult(null))!
            .SetPositiveButton(L("保存"), (_, _) => result.TrySetResult(editor.Text))!.Create()!;
        dialog.CancelEvent += (_, _) => result.TrySetResult(null);
        dialog.Show();
        return result.Task;
    }

    private Task<bool> Confirm(string title, string details)
    {
        var result = new TaskCompletionSource<bool>();
        var dialog = new AlertDialog.Builder(activity).SetTitle(L(title))!.SetMessage(L(details))!
            .SetNegativeButton(L("取消"), (_, _) => result.TrySetResult(false))!.SetPositiveButton(L("继续"), (_, _) => result.TrySetResult(true))!.Create()!;
        dialog.CancelEvent += (_, _) => result.TrySetResult(false);
        dialog.Show();
        return result.Task;
    }
}
