using System.Buffers;

namespace AegiNext.Mobile.Engine;

/// <summary>Owns one mobile workbench document and serializes its editing and rendering operations.</summary>
public sealed class MobileEngineSession : IDisposable
{
    private static long lastOrder;
    private readonly long order = Interlocked.Increment(ref lastOrder);
    private readonly Lock gate = new();
    private readonly EngineSession session;
    private bool disposed;

    /// <summary>Creates an empty project. The host can supply a native scope for work on the rendering thread.</summary>
    public MobileEngineSession(Func<IDisposable>? beginRenderScope = null)
    {
        session = new(beginRenderScope);
    }

    public static bool HasSharedRenderer => EngineSession.HasSharedRenderer;

    /// <summary>Loads a serialized project and returns its workbench state as UTF-8 JSON.</summary>
    public byte[] Open(ReadOnlySpan<byte> document) => Execute(document, static (core, bytes) => core.Open(bytes));

    /// <summary>Serializes the current project.</summary>
    public byte[] Save() => Execute([], static (core, _) => core.Save());

    /// <summary>Executes an engine query using the mobile UTF-8 JSON protocol.</summary>
    public byte[] Query(ReadOnlySpan<byte> request) => Execute(request, static (core, bytes) => core.Query(bytes));

    /// <summary>Executes an editing command using the mobile UTF-8 JSON protocol.</summary>
    public byte[] Command(ReadOnlySpan<byte> request) => Execute(request, static (core, bytes) => core.Command(bytes));

    /// <summary>Returns independently owned premultiplied BGRA pixels for the requested frame.</summary>
    public byte[] Render(ReadOnlySpan<byte> request) => Execute(request, static (core, bytes) => core.Render(bytes).AsSpan().ToArray());

    /// <summary>Reads borrowed frame pixels synchronously while holding the session rendering lock.</summary>
    public void ReadRenderedPixels<T>(ReadOnlySpan<byte> request, ReadOnlySpanAction<byte, T> read, T context)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            read(session.Render(request), context);
        }
    }

    /// <summary>Writes the document using the host's synchronous replacement operation and returns the updated state.</summary>
    public byte[] OverwriteDocument(string path, Action<byte[]> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return session.OverwriteDocument(path, write);
        }
    }

    /// <summary>Commits the prepared resource transaction to this document.</summary>
    public byte[] CommitResources(MobileEngineSession preparation)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        if (ReferenceEquals(this, preparation))
        {
            throw new InvalidOperationException("工程资源准备会话已失效。");
        }

        var first = order < preparation.order ? this : preparation;
        var second = order < preparation.order ? preparation : this;
        lock (first.gate)
        {
            lock (second.gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ObjectDisposedException.ThrowIf(preparation.disposed, preparation);
                return session.CommitResourceEdit(preparation.session);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            session.Dispose();
        }
    }

    private byte[] Execute(ReadOnlySpan<byte> request, Func<EngineSession, ReadOnlySpan<byte>, byte[]> operation)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return operation(session, request);
        }
    }
}
