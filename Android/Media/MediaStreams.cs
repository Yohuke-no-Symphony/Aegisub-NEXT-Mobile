using Android.Media;
using Java.Nio;

namespace AegiNext.Mobile.AndroidApp;

internal static class MediaStreams
{
    internal static List<MediaStreamInfo> Inspect(string path)
    {
        using var extractor = new MediaExtractor();
        extractor.SetDataSource(path);
        var streams = new List<MediaStreamInfo>();
        for (var i = 0; i < extractor.TrackCount; i++)
        {
            using var format = extractor.GetTrackFormat(i);
            var mime = format.GetString(MediaFormat.KeyMime) ?? "";
            if (!mime.StartsWith("audio/") && !mime.StartsWith("video/"))
            {
                continue;
            }
            streams.Add(new(i, mime, Integer(format, "width"), Integer(format, "height"), Integer(format, "rotation-degrees"),
                format.ContainsKey("durationUs") ? format.GetLong("durationUs") : 0, Integer(format, "color-transfer") is 6 or 7,
                format.ContainsKey("language") ? format.GetString("language") ?? "" : "", FrameRate(format)));
        }
        return streams;
    }

    internal static int Integer(MediaFormat format, string key) => format.ContainsKey(key) ? format.GetInteger(key) : 0;

    internal static double ContainerDuration(string path, IReadOnlyList<MediaStreamInfo> streams)
    {
        try
        {
            using var file = new MediaMetadataRetriever();
            file.SetDataSource(path);
            if (long.TryParse(file.ExtractMetadata(MetadataKey.Duration), System.Globalization.CultureInfo.InvariantCulture, out var duration) &&
                duration > 0)
            {
                return duration / 1000d;
            }
        }
        catch (Java.Lang.RuntimeException)
        {
            // Not all containers expose their duration via the platform metadata retriever.
        }
        return streams.Select(stream => stream.DurationUs / 1_000_000d).DefaultIfEmpty().Max();
    }

    private static double FrameRate(MediaFormat format)
    {
        if (!format.ContainsKey(MediaFormat.KeyFrameRate))
        {
            return 0;
        }
        try
        {
            return format.GetFloat(MediaFormat.KeyFrameRate);
        }
        catch (Java.Lang.ClassCastException)
        {
            return format.GetInteger(MediaFormat.KeyFrameRate);
        }
    }

    internal static string Select(string source, IReadOnlyList<MediaStreamInfo> streams, int? video, int? audio,
        string scratch, CancellationToken token)
    {
        var selection = streams.Where(s => s.Index == video || s.Index == audio).ToList();
        if (selection.Count == 0)
        {
            throw new InvalidDataException("请选择至少一条可播放的音视频流。");
        }
        if (selection.Count == streams.Count)
        {
            return source;
        }
        using var extractor = new MediaExtractor();
        extractor.SetDataSource(source);
        using var muxer = new MediaMuxer(scratch, MuxerOutputType.Mpeg4);
        var mapping = new Dictionary<int, int>();
        var capacity = 2 * 1024 * 1024;
        foreach (var stream in selection)
        {
            using var format = extractor.GetTrackFormat(stream.Index);
            mapping.Add(stream.Index, muxer.AddTrack(format));
            extractor.SelectTrack(stream.Index);
            capacity = Math.Max(capacity, Integer(format, MediaFormat.KeyMaxInputSize));
            if (stream.Video)
            {
                muxer.SetOrientationHint(stream.Rotation);
            }
        }
        muxer.Start();
        using var info = new MediaCodec.BufferInfo();
        var buffer = ByteBuffer.AllocateDirect(capacity)!;
        try
        {
            while (extractor.SampleTrackIndex >= 0)
            {
                token.ThrowIfCancellationRequested();
                var length = checked((int)extractor.SampleSize);
                if (length > buffer.Capacity())
                {
                    buffer.Dispose();
                    buffer = ByteBuffer.AllocateDirect(length)!;
                }
                buffer.Clear();
                var size = extractor.ReadSampleData(buffer, 0);
                if (size < 0)
                {
                    break;
                }
                var flags = extractor.SampleFlags.HasFlag(MediaExtractorSampleFlags.Sync) ? MediaCodecBufferFlags.KeyFrame : 0;
                info.Set(0, size, extractor.SampleTime, flags);
                muxer.WriteSampleData(mapping[extractor.SampleTrackIndex], buffer, info);
                extractor.Advance();
            }
            muxer.Stop();
            return scratch;
        }
        finally
        {
            buffer.Dispose();
        }
    }
}
