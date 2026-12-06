using Android.Graphics;
using AegiNext.Mobile.Engine;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class OverlayBitmap
{
    internal static Bitmap Render(MobileEngineSession session, double time, int width, int height, string directory, JsonArray? ids)
    {
        var request = new JsonObject
        {
            ["time"] = EngineJson.Time(time),
            ["projectDirectory"] = directory,
            ["previewWidth"] = width,
            ["previewHeight"] = height,
            ["ids"] = ids?.DeepClone()
        };
        var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
        try
        {
            session.ReadRenderedPixels(EngineJson.Bytes(request), CopyPixels, bitmap);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static unsafe void CopyPixels(ReadOnlySpan<byte> source, Bitmap bitmap)
    {
        if (source.IsEmpty)
        {
            return;
        }
        var address = bitmap.LockPixels();
        try
        {
            if (source.Length != checked(bitmap.Width * bitmap.Height * 4))
            {
                throw new InvalidDataException("字幕渲染缓冲区尺寸有误。");
            }
            for (var y = 0; y < bitmap.Height; y++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(source.Slice(y * bitmap.Width * 4, bitmap.Width * 4));
                var target = new Span<uint>((void*)(address + y * bitmap.RowBytes), row.Length);
                for (var x = 0; x < row.Length; x++)
                {
                    var bgra = row[x];
                    target[x] = (bgra & 0xff00ff00) | (bgra & 0xff) << 16 | (bgra >> 16 & 0xff);
                }
            }
        }
        finally
        {
            bitmap.UnlockPixels();
        }
    }
}
