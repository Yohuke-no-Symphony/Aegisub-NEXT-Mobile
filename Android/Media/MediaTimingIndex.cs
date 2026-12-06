using Android.Media;
using System.Text.Json;

namespace AegiNext.Mobile.AndroidApp;

internal static class MediaTimingIndex
{
    private const int FRAME_LIMIT = 2_000_000;

    internal static string Read(string path, int track, EditingTimestamp offset, CancellationToken token)
    {
        var samples = ReadSamples(path, track, token);
        if (!samples.Values.Any(value => value))
        {
            throw new IOException("视频没有可用的关键帧时间。");
        }
        using var buffer = new MemoryStream();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteStartArray("frameTimes");
        foreach (var sample in samples.Keys)
        {
            token.ThrowIfCancellationRequested();
            var time = new EditingTimestamp(sample, 1_000_000) - offset;
            writer.WriteStartObject();
            writer.WriteNumber("numerator", time.Numerator);
            writer.WriteNumber("denominator", time.Denominator);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("keyframes");
        var frame = 0;
        foreach (var keyframe in samples.Values)
        {
            if (keyframe)
            {
                writer.WriteNumberValue(frame);
            }
            frame++;
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    internal static long[] ReadFrameTimes(string path, CancellationToken token)
    {
        try
        {
            return ReadSamples(path, null, token).Keys.ToArray();
        }
        catch (Exception error) when (error is IOException or Java.IO.IOException or Java.Lang.IllegalArgumentException or Java.Lang.IllegalStateException)
        {
            return [];
        }
    }

    internal static long DecoderPosition(double seconds, long[] frameTimes)
    {
        if (frameTimes.Length == 0)
        {
            return (long)Math.Floor(seconds * 1000);
        }
        var match = Array.BinarySearch(frameTimes, (long)Math.Round(seconds * 1_000_000d));
        var containing = match >= 0 ? match : Math.Max(0, ~match - 1);
        return Math.Max(0, frameTimes[containing] / 1000);
    }

    internal static double Step(double seconds, int frames, long[] frameTimes)
    {
        var match = Array.BinarySearch(frameTimes, (long)Math.Round(seconds * 1_000_000d));
        long index = match >= 0 ? (long)match + frames : (long)~match + (frames > 0 ? frames - 1 : frames);
        return frameTimes[Math.Clamp(index, 0, frameTimes.LongLength - 1)] / 1_000_000d;
    }

    private static SortedDictionary<long, bool> ReadSamples(string path, int? track, CancellationToken token)
    {
        using var source = new MediaExtractor();
        source.SetDataSource(path);
        if (track is null)
        {
            for (var ordinal = 0; ordinal < source.TrackCount; ordinal++)
            {
                using var format = source.GetTrackFormat(ordinal);
                if (format.GetString(MediaFormat.KeyMime)?.StartsWith("video/", StringComparison.Ordinal) == true)
                {
                    track = ordinal;
                    break;
                }
            }
        }
        var samples = new SortedDictionary<long, bool>();
        if (track is null)
        {
            return samples;
        }
        source.SelectTrack(track.Value);
        var count = 0;
        while (source.SampleTrackIndex >= 0)
        {
            token.ThrowIfCancellationRequested();
            if (++count > FRAME_LIMIT)
            {
                throw new IOException("视频帧数超过计时索引支持的上限。");
            }
            var time = source.SampleTime;
            samples[time] = source.SampleFlags.HasFlag(MediaExtractorSampleFlags.Sync) || samples.GetValueOrDefault(time);
            source.Advance();
        }
        return samples;
    }
}
