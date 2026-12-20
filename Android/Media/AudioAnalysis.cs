using Android.Media;

namespace AegiNext.Mobile.AndroidApp;

internal static class AudioAnalysis
{
    internal const int SAMPLE_RATE = AudioPcmFile.TIMING_SAMPLE_RATE;
    internal const int GRAPH_SAMPLE_RATE = AudioPcmFile.GRAPH_SAMPLE_RATE;

    internal static void Decode(string source, int track, string output, long sampleCount, Action<double> progress, CancellationToken token)
    {
        using var extractor = new MediaExtractor();
        extractor.SetDataSource(source);
        extractor.SelectTrack(track);
        using var format = extractor.GetTrackFormat(track);
        var mime = format.GetString(MediaFormat.KeyMime) ?? throw new InvalidDataException("音轨缺少格式。");
        var rate = format.GetInteger(MediaFormat.KeySampleRate);
        var channels = format.GetInteger(MediaFormat.KeyChannelCount);
        var encoding = 2;
        using var codec = MediaCodec.CreateDecoderByType(mime)!;
        codec.Configure(format, null, null, 0);
        codec.Start();
        using var info = new MediaCodec.BufferInfo();
        using var stream = File.Create(output);
        var writer = new AudioPcmTimelineWriter(stream, GRAPH_SAMPLE_RATE, sampleCount);
        var inputDone = false;
        var bytes = Array.Empty<byte>();
        var mono = Array.Empty<float>();
        var lastProgress = 0d;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!inputDone)
            {
                var input = codec.DequeueInputBuffer(5000);
                if (input >= 0)
                {
                    using var buffer = codec.GetInputBuffer(input)!;
                    buffer.Clear();
                    var size = extractor.ReadSampleData(buffer, 0);
                    inputDone = size < 0;
                    codec.QueueInputBuffer(input, 0, Math.Max(0, size), inputDone ? 0 : extractor.SampleTime,
                        inputDone ? MediaCodecBufferFlags.EndOfStream : 0);
                    if (!inputDone)
                    {
                        extractor.Advance();
                    }
                }
            }
            var index = codec.DequeueOutputBuffer(info, 5000);
            if (index == (int)MediaCodecInfoState.OutputFormatChanged)
            {
                using var actual = codec.OutputFormat;
                rate = actual.GetInteger(MediaFormat.KeySampleRate);
                channels = actual.GetInteger(MediaFormat.KeyChannelCount);
                encoding = actual.ContainsKey("pcm-encoding") ? actual.GetInteger("pcm-encoding") : 2;
                continue;
            }
            if (index < 0)
            {
                continue;
            }
            try
            {
                if (info.Size > 0)
                {
                    if (rate <= 0 || channels <= 0)
                    {
                        throw new InvalidDataException("无效的音频采样格式。");
                    }
                    using var buffer = codec.GetOutputBuffer(index)!;
                    buffer.Position(info.Offset);
                    buffer.Limit(info.Offset + info.Size);
                    if (bytes.Length < info.Size)
                    {
                        bytes = new byte[info.Size];
                    }
                    buffer.Get(bytes, 0, info.Size);
                    var frames = AudioPcmConversion.FrameCount(info.Size, encoding, channels);
                    if (mono.Length < frames)
                    {
                        mono = new float[frames];
                    }
                    AudioPcmConversion.Mono(bytes.AsSpan(0, info.Size), mono.AsSpan(0, frames), encoding, channels);
                    writer.Append(mono.AsSpan(0, frames), info.PresentationTimeUs, rate);
                    var fraction = Math.Clamp(info.PresentationTimeUs * (GRAPH_SAMPLE_RATE / 1_000_000d) / Math.Max(1, sampleCount), 0, 1);
                    if (fraction - lastProgress >= .01)
                    {
                        progress(fraction);
                        lastProgress = fraction;
                    }
                }
            }
            finally
            {
                codec.ReleaseOutputBuffer(index, false);
            }
            if (info.Flags.HasFlag(MediaCodecBufferFlags.EndOfStream))
            {
                break;
            }
        }
        writer.Complete();
        codec.Stop();
        if (!writer.HasSamples)
        {
            throw new InvalidDataException("所选音轨没有可用的采样。");
        }
        progress(1);
    }
}
