using System.Runtime.InteropServices;

namespace AegiNext.Mobile.Engine;

internal readonly partial struct AppleAutoreleasePool : IDisposable
{
    private readonly nint token;

    private AppleAutoreleasePool(nint token)
    {
        this.token = token;
    }

    internal static AppleAutoreleasePool Begin()
    {
        return new(OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() ? Push() : 0);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (token != 0)
        {
            Pop(token);
        }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint Push();

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void Pop(nint token);
}
