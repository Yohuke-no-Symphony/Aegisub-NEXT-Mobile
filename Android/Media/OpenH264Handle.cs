using Android.Media;
using Java.Nio;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class OpenH264Handle : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string LIBRARY = "aeginext_avc";

    internal OpenH264Handle(int width, int height, int bitrate, float rate, int standard) : base(true)
    {
        SetHandle(Open(width, height, bitrate, rate, standard));
        if (IsInvalid)
        {
            throw new Java.Lang.IllegalStateException($"OpenH264 无法初始化 {width}×{height} 编码。");
        }
    }

    internal byte[] ParameterSet(int type)
    {
        var pointer = Header(this, type, out var size);
        var result = new byte[size];
        Marshal.Copy(pointer, result, 0, size);
        return result;
    }

    internal unsafe void Encode(Image frame, ref ByteBuffer? buffer, MediaCodec.BufferInfo info)
    {
        var planes = frame.GetPlanes()!;
        try
        {
            if (planes.Length != 1)
            {
                throw new Java.Lang.IllegalStateException("压制画面未提供 RGBA 图像。");
            }
            var plane = planes[0];
            using var input = plane.Buffer!;
            var pointer = input.GetDirectBufferAddress();
            if (pointer == IntPtr.Zero)
            {
                throw new Java.Lang.IllegalStateException("无法读取 RGBA 图像缓冲区。");
            }
            var timeUs = frame.Timestamp / 1000;
            var result = EncodeFrame(this, pointer + input.Position(), input.Remaining(), plane.RowStride, plane.PixelStride,
                timeUs, out var size, out var keyFrame);
            if (result == IntPtr.Zero || size <= 0)
            {
                throw new Java.Lang.IllegalStateException($"OpenH264 无法编码 {timeUs} 微秒处的视频帧。");
            }
            if (buffer is null || buffer.Capacity() < size)
            {
                buffer?.Dispose();
                buffer = ByteBuffer.AllocateDirect(size)!;
            }
            buffer.Clear();
            new ReadOnlySpan<byte>((void*)result, size).CopyTo(new Span<byte>((void*)buffer.GetDirectBufferAddress(), size));
            buffer.Limit(size);
            info.Set(0, size, timeUs, keyFrame == 1 ? MediaCodecBufferFlags.KeyFrame : MediaCodecBufferFlags.None);
        }
        finally
        {
            foreach (var plane in planes)
            {
                plane.Dispose();
            }
        }
    }

    /// <inheritdoc />
    protected override bool ReleaseHandle()
    {
        Close(handle);
        return true;
    }

    [DllImport(LIBRARY, EntryPoint = "aegi_avc_open")]
    private static extern IntPtr Open(int width, int height, int bitrate, float rate, int standard);

    [DllImport(LIBRARY, EntryPoint = "aegi_avc_header")]
    private static extern IntPtr Header(OpenH264Handle encoder, int type, out int length);

    [DllImport(LIBRARY, EntryPoint = "aegi_avc_encode")]
    private static extern IntPtr EncodeFrame(OpenH264Handle encoder, IntPtr rgba, int bytes, int rowStride,
        int pixelStride, long timeUs, out int size, out int keyFrame);

    [DllImport(LIBRARY, EntryPoint = "aegi_avc_close")]
    private static extern void Close(IntPtr encoder);
}
