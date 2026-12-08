using Android.Provider;
using AegiNext.Application.Workspace;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class DocumentStore
{
    private const string WORKSPACE_BACKUP = ".config.user.previous.json";

    internal byte[] ReadWorkspaceSidecar(Uri tree)
    {
        var directory = Child(tree, TreeRoot(tree), ProjectWorkspaceStateStore.DIRECTORY_NAME);
        if (directory is null)
        {
            return [];
        }
        var file = Child(tree, directory, ProjectWorkspaceStateStore.FILE_NAME) ?? Child(tree, directory, WORKSPACE_BACKUP);
        return file is null ? [] : ReadWorkspaceDocument(file);
    }

    internal void ReplaceWorkspaceSidecar(Uri tree, byte[] expected, byte[] bytes)
    {
        var folder = TreeRoot(tree);
        var directory = Child(tree, folder, ProjectWorkspaceStateStore.DIRECTORY_NAME) ??
            DocumentsContract.CreateDocument(resolver, folder, DocumentsContract.Document.MimeTypeDir,
                ProjectWorkspaceStateStore.DIRECTORY_NAME) ?? throw new IOException("无法创建工程状态目录。");
        if (Name(directory) != ProjectWorkspaceStateStore.DIRECTORY_NAME)
        {
            throw new IOException("文件提供方不支持工程状态目录。");
        }
        var existing = Child(tree, directory, ProjectWorkspaceStateStore.FILE_NAME);
        var previous = Child(tree, directory, WORKSPACE_BACKUP);
        var latest = existing ?? previous;
        if (!(latest is null ? [] : ReadWorkspaceDocument(latest)).AsSpan().SequenceEqual(expected))
        {
            throw new IOException("工程状态已在其他窗口修改。");
        }
        var stagingName = ".workspace-" + Guid.NewGuid().ToString("N") + ".json";
        var staging = DocumentsContract.CreateDocument(resolver, directory, "application/json", stagingName)
            ?? throw new IOException("无法暂存工程状态。");
        var promoted = false;
        try
        {
            Write(staging, output => output.Write(bytes));
            if (existing is not null)
            {
                if (previous is not null)
                {
                    if (!DocumentsContract.DeleteDocument(resolver, previous))
                    {
                        throw new IOException("无法清理旧的工程状态副本。");
                    }
                }
                previous = RenameWorkspaceDocument(existing, WORKSPACE_BACKUP);
            }
            try
            {
                RenameWorkspaceDocument(staging, ProjectWorkspaceStateStore.FILE_NAME);
                promoted = true;
            }
            finally
            {
                if (!promoted && previous is not null && Child(tree, directory, ProjectWorkspaceStateStore.FILE_NAME) is null)
                {
                    RenameWorkspaceDocument(previous, ProjectWorkspaceStateStore.FILE_NAME);
                }
            }
            if (previous is not null)
            {
                DeleteWorkspaceDocument(previous);
            }
        }
        finally
        {
            if (!promoted)
            {
                DeleteWorkspaceDocument(staging);
            }
        }
    }

    private byte[] ReadWorkspaceDocument(Uri file)
    {
        using var input = resolver.OpenInputStream(file) ?? throw new IOException("无法读取工程状态。");
        using var buffer = new MemoryStream();
        var chunk = new byte[8 * 1024];
        while (input.Read(chunk, 0, chunk.Length) is var count && count > 0)
        {
            if (buffer.Length + count > ProjectWorkspaceStateStore.MAXIMUM_FILE_BYTES)
            {
                throw new InvalidDataException("工程状态文件过大。");
            }
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    private Uri RenameWorkspaceDocument(Uri file, string name)
    {
        var renamed = DocumentsContract.RenameDocument(resolver, file, name) ??
            throw new IOException("文件提供方不支持安全替换工程状态。");
        if (Name(renamed) != name)
        {
            throw new IOException("文件提供方未保留工程状态文件名。");
        }
        return renamed;
    }

    private void DeleteWorkspaceDocument(Uri file)
    {
        try
        {
            DocumentsContract.DeleteDocument(resolver, file);
        }
        catch (Exception error) when (error is Java.IO.IOException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            global::Android.Util.Log.Warn("AegiNextWorkspace", error.Message);
        }
    }
}
