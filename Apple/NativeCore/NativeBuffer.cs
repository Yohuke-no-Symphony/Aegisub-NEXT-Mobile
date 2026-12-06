using System.Runtime.InteropServices;

namespace AegiNext.Mobile.Engine;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeBuffer
{
    internal byte* Data;
    internal nuint Length;
}
