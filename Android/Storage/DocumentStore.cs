using Android.Content;
using Android.Provider;
using Android.Systems;
using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class DocumentStore(Context context)
{
    private readonly ContentResolver resolver = context.ContentResolver!;
    private readonly string root = Path.Combine(context.FilesDir!.AbsolutePath, "documents");

    internal string DirectoryFor(Uri document)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document.ToString()!)));
        return Directory.CreateDirectory(Path.Combine(root, key)).FullName;
    }

    internal string Name(Uri uri)
    {
        using var cursor = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
        var name = cursor?.MoveToFirst() == true ? cursor.GetString(0) : uri.LastPathSegment;
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name is "." or "..")
        {
            throw new IOException("文件提供方没有返回有效的文件名。");
        }
        return name;
    }

    internal void Remember(Uri uri, ActivityFlags flags)
    {
        var permissions = flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        if (permissions != 0 && flags.HasFlag(ActivityFlags.GrantPersistableUriPermission))
        {
            resolver.TakePersistableUriPermission(uri, permissions);
        }
    }

    internal string LocalCopy(Uri uri)
    {
        var path = Path.Combine(DirectoryFor(uri), Name(uri));
        CopyFrom(uri, path);
        return path;
    }

    internal string LocalAsset(Uri uri, Uri? tree, string projectDirectory)
    {
        try
        {
            if (ProjectAssetPath(uri, tree, projectDirectory) is { } path)
            {
                CopyFrom(uri, path);
                return path;
            }
        }
        catch (Java.Lang.SecurityException)
        {
            // A document picked outside the tree still has its own read grant.
        }
        catch (Java.Lang.UnsupportedOperationException)
        {
        }
        return LocalCopy(uri);
    }

    internal string? ProjectAssetPath(Uri uri, Uri? tree, string projectDirectory)
    {
        if (tree is not null && tree.Authority == uri.Authority && DocumentsContract.IsDocumentUri(context, uri))
        {
            var rootId = DocumentsContract.GetTreeDocumentId(tree);
            var targetId = DocumentsContract.GetDocumentId(uri);
            var target = DocumentsContract.BuildDocumentUriUsingTree(tree, targetId)!;
            try
            {
                if (DocumentsContract.IsChildDocument(resolver, TreeRoot(tree), target))
                {
                    using var description = DocumentsContract.FindDocumentPath(resolver, target);
                    var ids = description?.GetPath()?.ToArray() ?? [];
                    var rootIndex = Array.IndexOf(ids, rootId);
                    if (rootIndex >= 0 && rootIndex + 1 < ids.Length && ids[^1] == targetId)
                    {
                        var names = ids.Skip(rootIndex + 1).Select(id => Name(DocumentsContract.BuildDocumentUriUsingTree(tree, id)!));
                        return Path.Combine(projectDirectory, Path.Combine(names.ToArray()));
                    }
                }
            }
            catch (Java.Lang.UnsupportedOperationException)
            {
                // Some providers only implement direct child enumeration.
            }
            catch (Java.Lang.SecurityException)
            {
                // A document picked outside the tree still has its own read grant.
            }
        }
        return null;
    }

    internal Task CopyImageToStage(Uri uri, string path, CancellationToken token) => CopyToStage(uri, path, token);

    internal async Task<long> CopyToStage(Uri uri, string path, CancellationToken token, long maximumBytes = long.MaxValue)
    {
        token.ThrowIfCancellationRequested();
        using var input = resolver.OpenInputStream(uri) ?? throw new IOException("无法读取所选文件。");
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long written = 0;
            while (await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) is var count && count > 0)
            {
                written += count;
                if (written > maximumBytes)
                {
                    throw new InvalidDataException("所选文件超过资源包大小限制。");
                }
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            output.Flush(true);
            return written;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal void CopyFrom(Uri uri, string path)
    {
        using var input = resolver.OpenInputStream(uri) ?? throw new IOException("无法读取所选文件。");
        AtomicWrite(path, input.CopyTo);
    }

    internal void Write(Uri uri, Action<Stream> writer)
    {
        using var output = resolver.OpenOutputStream(uri, "rwt") ?? throw new IOException("无法写入所选文件。");
        writer(output);
        output.Flush();
    }

    internal static void AtomicWrite(string path, Action<Stream> writer)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                writer(stream);
                stream.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal Uri? ParentGrant(Uri document, string name)
    {
        foreach (var grant in resolver.PersistedUriPermissions ?? [])
        {
            var tree = grant.Uri;
            if (tree is null || !grant.IsReadPermission || !DocumentsContract.IsTreeUri(tree))
            {
                continue;
            }
            try
            {
                if (ProjectInFolder(tree, document, name) is not null)
                {
                    return tree;
                }
            }
            catch (Java.Lang.SecurityException)
            {
            }
        }
        return null;
    }

    internal Uri? ProjectInFolder(Uri tree, Uri document, string name)
    {
        var child = Child(tree, TreeRoot(tree), name);
        if (child is null)
        {
            return null;
        }
        if (child.Equals(document) || (child.Authority == document.Authority
            && DocumentsContract.IsDocumentUri(context, document)
            && DocumentsContract.GetDocumentId(child) == DocumentsContract.GetDocumentId(document)))
        {
            return child;
        }
        return SameLocalFile(document, child) ? child : null;
    }

    private bool SameLocalFile(Uri document, Uri child)
    {
        try
        {
            using var original = resolver.OpenFileDescriptor(document, "r");
            if (original?.FileDescriptor is not { } originalDescriptor)
            {
                original?.Close();
                return false;
            }
            try
            {
                using var selected = resolver.OpenFileDescriptor(child, "r");
                try
                {
                    if (selected?.FileDescriptor is not { } selectedDescriptor)
                    {
                        return false;
                    }
                    using var originalStat = Os.Fstat(originalDescriptor);
                    using var selectedStat = Os.Fstat(selectedDescriptor);
                    return originalStat is not null && selectedStat is not null
                        && OsConstants.S_ISREG(originalStat.StMode) && OsConstants.S_ISREG(selectedStat.StMode)
                        && originalStat.StIno != 0 && originalStat.StDev == selectedStat.StDev
                        && originalStat.StIno == selectedStat.StIno;
                }
                finally
                {
                    selected?.Close();
                }
            }
            finally
            {
                original.Close();
            }
        }
        catch (Exception error) when (error is Java.IO.IOException or Java.Lang.SecurityException
            or Java.Lang.UnsupportedOperationException or Java.Lang.IllegalArgumentException or ErrnoException)
        {
            return false;
        }
    }

    internal Uri? Child(Uri tree, Uri parent, string name)
    {
        var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, DocumentsContract.GetDocumentId(parent))!;
        using var cursor = resolver.Query(children, [DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName], null, null, null);
        while (cursor?.MoveToNext() == true)
        {
            if (cursor.GetString(1) == name)
            {
                return DocumentsContract.BuildDocumentUriUsingTree(tree, cursor.GetString(0));
            }
        }
        return null;
    }

    internal static Uri TreeRoot(Uri tree) => DocumentsContract.BuildDocumentUriUsingTree(tree, DocumentsContract.GetTreeDocumentId(tree))!;

    private Uri? Resolve(Uri tree, string relativePath, List<Uri>? created = null)
    {
        var parent = TreeRoot(tree);
        var parts = relativePath.Replace('\\', '/').Split('/');
        if (parts.Any(part => part is "" or ".." or ".") || Path.IsPathRooted(relativePath))
        {
            return null;
        }
        for (var index = 0; index < parts.Length; index++)
        {
            var next = Child(tree, parent, parts[index]);
            if (next is null && created is not null)
            {
                var type = index + 1 == parts.Length ? "application/octet-stream" : DocumentsContract.Document.MimeTypeDir;
                next = DocumentsContract.CreateDocument(resolver, parent, type, parts[index]);
                if (next is not null)
                {
                    created.Add(next);
                }
                if (next is not null && Name(next) != parts[index])
                {
                    throw new IOException("同名文件已被其他操作创建。");
                }
            }
            if (next is null)
            {
                return null;
            }
            parent = next;
        }
        return parent;
    }

    internal static IEnumerable<string> RelativeResources(byte[] document)
    {
        var assets = JsonNode.Parse(document)?["assets"]?.AsArray() ?? [];
        return assets.Select(asset => asset?["relativePath"]?.ToString()).OfType<string>()
            .Where(path => path.Length > 0 && !Path.IsPathRooted(path) && !path.Replace('\\', '/').Split('/').Any(part => part is ".." or "." or ""))
            .Distinct(StringComparer.Ordinal);
    }

    internal void PullResources(Uri tree, string directory, byte[] document)
    {
        foreach (var relative in RelativeResources(document))
        {
            var source = Resolve(tree, relative);
            if (source is not null)
            {
                CopyFrom(source, Path.Combine(directory, relative));
            }
        }
    }

    internal void WriteWithResources(Uri tree, string directory, byte[] document, Action commit)
    {
        var created = new List<Uri>();
        try
        {
            foreach (var relative in RelativeResources(document))
            {
                var file = Path.Combine(directory, relative);
                if (!File.Exists(file))
                {
                    continue;
                }
                using var local = File.OpenRead(file);
                if (Resolve(tree, relative) is { } existing)
                {
                    using var remote = resolver.OpenInputStream(existing) ?? throw new IOException("无法读取工程资源。");
                    if (!SHA256.HashData(remote).SequenceEqual(SHA256.HashData(local)))
                    {
                        throw new IOException($"工程文件夹已有同名但内容不同的资源：{relative}");
                    }
                    continue;
                }
                var target = Resolve(tree, relative, created) ?? throw new IOException("无法创建工程资源。");
                if (!created.Contains(target))
                {
                    throw new IOException($"资源已被另一个操作创建：{relative}");
                }
                Write(target, local.CopyTo);
            }
            commit();
        }
        catch (Exception error)
        {
            var failures = new List<Exception> { error };
            foreach (var uri in created.AsEnumerable().Reverse())
            {
                try
                {
                    if (!DocumentsContract.DeleteDocument(resolver, uri))
                    {
                        throw new IOException($"无法清理未保存的资源：{uri.LastPathSegment}");
                    }
                }
                catch (Exception cleanupError)
                {
                    failures.Add(cleanupError);
                }
            }
            if (failures.Count > 1)
            {
                throw new IOException("工程保存失败，部分新增资源未能清理。", new System.AggregateException(failures));
            }
            throw;
        }
    }
}
