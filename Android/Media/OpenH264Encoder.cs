using Android.Graphics;
using Android.Media;
using Android.Views;
using AndroidX.Media3.Common;
using AndroidX.Media3.Decoder;
using AndroidX.Media3.Transformer;
using Java.Nio;
using FrameFormat = AndroidX.Media3.Common.Format;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class OpenH264Encoder : Java.Lang.Object, ICodec
{
    private readonly OpenH264Handle encoder;
    private readonly ImageReader reader;
    private readonly MediaCodec.BufferInfo info = new();
    private ByteBuffer? buffer;
    private volatile bool finishRequested;
    private bool hasBuffer;
    private bool outputEnded;
    private bool released;

    internal OpenH264Encoder(FrameFormat format, int bitrate)
    {
        ConfigurationFormat = format;
        var standard = format.ColorInfo?.ColorSpace ?? (int)ColorStandard.Bt709;
        if (standard is not ((int)ColorStandard.Bt601Ntsc or (int)ColorStandard.Bt601Pal or (int)ColorStandard.Bt2020))
        {
            standard = (int)ColorStandard.Bt709;
        }
        encoder = new OpenH264Handle(format.Width, format.Height, bitrate, format.FrameRate > 0 ? format.FrameRate : 30, standard);
        try
        {
            using var colors = new ColorInfo.Builder().SetColorRange((int)ColorRange.Limited)!
                .SetColorSpace(standard)!.SetColorTransfer((int)ColorTransfer.SdrVideo)!.Build()!;
            OutputFormat = format.BuildUpon()!.SetColorInfo(colors)!.SetAverageBitrate(bitrate)!
                .SetInitializationData([encoder.ParameterSet(7), encoder.ParameterSet(8)])!.Build()!;
            reader = ImageReader.NewInstance(format.Width, format.Height, (ImageFormatType)global::Android.Graphics.Format.Rgba8888, 2)!;
            InputSurface = reader.Surface!;
        }
        catch
        {
            encoder.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public FrameFormat ConfigurationFormat { get; }

    /// <inheritdoc />
    public FrameFormat InputFormat => ConfigurationFormat;

    /// <inheritdoc />
    public Surface InputSurface { get; }

    /// <inheritdoc />
    public string Name => "OpenH264";

    /// <inheritdoc />
    public bool IsEnded => outputEnded;

    /// <inheritdoc />
    public int MaxPendingFrameCount => 1;

    /// <inheritdoc />
    public FrameFormat OutputFormat { get; }

    /// <inheritdoc />
    public ByteBuffer? OutputBuffer => Poll() ? buffer : null;

    /// <inheritdoc />
    public MediaCodec.BufferInfo? OutputBufferInfo => Poll() ? info : null;

    /// <inheritdoc />
    public void SignalEndOfInputStream() => finishRequested = true;

    /// <inheritdoc />
    public bool MaybeDequeueInputBuffer(DecoderInputBuffer? inputBuffer) => throw new Java.Lang.UnsupportedOperationException();

    /// <inheritdoc />
    public void QueueInputBuffer(DecoderInputBuffer? inputBuffer) => throw new Java.Lang.UnsupportedOperationException();

    /// <inheritdoc />
    public void ReleaseOutputBuffer(long renderPresentationTimeUs) => ReleaseOutputBuffer(false);

    /// <inheritdoc />
    public void ReleaseOutputBuffer(bool render) => hasBuffer = false;

    /// <inheritdoc />
    public void Release()
    {
        if (released)
        {
            return;
        }
        released = true;
        try
        {
            reader.Close();
        }
        finally
        {
            reader.Dispose();
            InputSurface.Dispose();
            encoder.Dispose();
            buffer?.Dispose();
            info.Dispose();
        }
    }

    private bool Poll()
    {
        if (hasBuffer || outputEnded)
        {
            return hasBuffer;
        }
        var finish = finishRequested;
        using var frame = reader.AcquireNextImage();
        if (frame is null)
        {
            outputEnded = finish;
            return false;
        }
        try
        {
            encoder.Encode(frame, ref buffer, info);
            hasBuffer = true;
            return true;
        }
        finally
        {
            frame.Close();
        }
    }
}
