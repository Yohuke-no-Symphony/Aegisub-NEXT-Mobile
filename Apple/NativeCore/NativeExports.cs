using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace AegiNext.Mobile.Engine;

internal static unsafe class NativeExports
{
    private const int SUCCESS = 0;
    private const int FAILURE = 1;
    private const uint ABI_VERSION = 1;
    private static readonly ConcurrentDictionary<ulong, MobileEngineSession> sessions = new();
    private static long lastSession;

    [UnmanagedCallersOnly(EntryPoint = "aegnext_abi_version")]
    internal static uint AbiVersion() => ABI_VERSION;

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_create")]
    internal static int Create(ulong* handle)
    {
        if (handle is null)
        {
            return FAILURE;
        }

        *handle = 0;
        try
        {
            var id = checked((ulong)Interlocked.Increment(ref lastSession));
            if (!sessions.TryAdd(id, new MobileEngineSession(static () => AppleAutoreleasePool.Begin())))
            {
                return FAILURE;
            }

            *handle = id;
            return SUCCESS;
        }
        catch (Exception)
        {
            return FAILURE;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_release")]
    internal static void Release(ulong handle)
    {
        if (sessions.TryRemove(handle, out var session))
        {
            session.Dispose();
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_open")]
    internal static int Open(ulong handle, byte* data, nuint length, NativeBuffer* result)
    {
        return Execute(handle, data, length, result, static (session, bytes) => session.Open(bytes));
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_save")]
    internal static int Save(ulong handle, NativeBuffer* result)
    {
        return Execute(handle, null, 0, result, static (session, _) => session.Save());
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_overwrite_document")]
    internal static int OverwriteDocument(ulong handle, byte* path, nuint length, void* context,
        delegate* unmanaged<void*, byte*, nuint, int> write, NativeBuffer* result)
    {
        return Execute(handle, path, length, result, (session, bytes) =>
        {
            if (write == null)
            {
                throw new ArgumentNullException(nameof(write));
            }

            return session.OverwriteDocument(Encoding.UTF8.GetString(bytes), document =>
            {
                fixed (byte* data = document)
                {
                    if (write(context, data, (nuint)document.Length) != SUCCESS)
                    {
                        throw new IOException("The file provider could not replace the project.");
                    }
                }
            });
        });
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_commit_resources")]
    internal static int CommitResources(ulong target, ulong preparation, NativeBuffer* result)
    {
        return Execute(target, null, 0, result, (session, _) =>
        {
            if (!sessions.TryGetValue(preparation, out var prepared))
            {
                throw new InvalidOperationException("工程资源准备会话已失效。");
            }

            return session.CommitResources(prepared);
        });
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_query")]
    internal static int Query(ulong handle, byte* data, nuint length, NativeBuffer* result)
    {
        return Execute(handle, data, length, result, static (session, bytes) => session.Query(bytes));
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_command")]
    internal static int Command(ulong handle, byte* data, nuint length, NativeBuffer* result)
    {
        return Execute(handle, data, length, result, static (session, bytes) => session.Command(bytes));
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_renderer_available")]
    internal static int RendererAvailable() => MobileEngineSession.HasSharedRenderer ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "aegnext_session_render")]
    internal static int Render(ulong handle, byte* data, nuint length, NativeBuffer* result)
    {
        return Execute(handle, data, length, result, (session, bytes) =>
        {
            session.ReadRenderedPixels(bytes, static (pixels, target) => CopyResult((NativeBuffer*)target, pixels), (nint)result);
            return [];
        });
    }

    [UnmanagedCallersOnly(EntryPoint = "aegnext_buffer_release")]
    internal static void Free(NativeBuffer* result)
    {
        if (result is not null)
        {
            NativeMemory.Free(result->Data);
            *result = default;
        }
    }

    private static int Execute(ulong handle, byte* data, nuint length, NativeBuffer* result,
        Func<MobileEngineSession, ReadOnlySpan<byte>, byte[]> action)
    {
        if (result is null)
        {
            return FAILURE;
        }

        *result = default;
        try
        {
            if (!sessions.TryGetValue(handle, out var session))
            {
                throw new InvalidOperationException("The engine session is unavailable.");
            }

            if (data is null && length != 0)
            {
                throw new ArgumentException("The request has a length but no data.");
            }

            var bytes = new ReadOnlySpan<byte>(data, checked((int)length));
            CopyResult(result, action(session, bytes));

            return SUCCESS;
        }
        catch (Exception error)
        {
            try
            {
                CopyResult(result, Encoding.UTF8.GetBytes(error.Message));
            }
            catch (Exception)
            {
                return FAILURE;
            }

            return FAILURE;
        }
    }

    internal static void CopyResult(NativeBuffer* result, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var copy = (byte*)NativeMemory.Alloc((nuint)bytes.Length);
        bytes.CopyTo(new Span<byte>(copy, bytes.Length));
        result->Data = copy;
        result->Length = (nuint)bytes.Length;
    }
}
