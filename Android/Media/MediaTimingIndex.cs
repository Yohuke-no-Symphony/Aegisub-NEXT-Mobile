using Android.Media;
using System.Text.Json;

namespace AegiNext.Mobile.AndroidApp;

internal static class MediaTimingIndex
{
    private const int FRAME_LIMIT = 2_000_000;

    internal static string Read(string path, int track, EditingTimestamp offset, CancellationToken token)
    {
        using var source = new MediaExtractor();
        source.SetDataSource(path);
        source.SelectTrack(track);
        var samples = new SortedDictionary<long, bool>();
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
}
