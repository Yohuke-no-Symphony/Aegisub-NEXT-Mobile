using Android.Media.Metrics;
using AndroidX.Media3.Common;
using AndroidX.Media3.Transformer;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class OpenH264EncoderFactory(DefaultEncoderFactory encoders, int bitrate) : Java.Lang.Object, ICodecEncoderFactory
{
    /// <inheritdoc />
    public ICodec CreateForAudioEncoding(Format? format, LogSessionId? logSessionId)
        => encoders.CreateForAudioEncoding(format!, logSessionId)!;

    /// <inheritdoc />
    public bool AudioNeedsEncoding() => encoders.AudioNeedsEncoding();

    /// <inheritdoc />
    public bool VideoNeedsEncoding() => true;

    /// <inheritdoc />
    public ICodec CreateForVideoEncoding(Format? format, LogSessionId? logSessionId)
    {
        ArgumentNullException.ThrowIfNull(format);
        try
        {
            return new OpenH264Encoder(format, bitrate);
        }
        catch (Exception error)
        {
            throw ExportException.CreateForCodec(error as Java.Lang.Throwable ?? new Java.Lang.IllegalStateException(error.Message),
                ExportException.ErrorCodeEncoderInitFailed, new ExportException.CodecInfo(format.ToString(), true, false, "OpenH264"))!;
        }
    }
}
