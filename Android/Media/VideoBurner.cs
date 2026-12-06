using Android.Content;
using Android.Media;
using Android.OS;
using AndroidX.Media3.Common;
using AndroidX.Media3.Common.Audio;
using AndroidX.Media3.Effect;
using AndroidX.Media3.Transformer;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;
using Path = System.IO.Path;
using Presentation = AndroidX.Media3.Effect.Presentation;

namespace AegiNext.Mobile.AndroidApp;

internal static class VideoBurner
{
    internal static async Task ExportAsync(Context context, string source, string jobDirectory, int videoTrack, int? audioTrack,
        JsonObject options, IProgress<double> progress, CancellationToken token)
    {
        var streams = await Task.Run(() => MediaStreams.Inspect(source), token).ConfigureAwait(false);
        var video = streams.FirstOrDefault(stream => stream.Index == videoTrack && stream.Video)
            ?? throw new InvalidDataException("找不到所选的视频轨道。");
        if (video.Hdr)
        {
            throw new InvalidDataException("当前版本只支持 SDR 视频压制。请先将 HDR 素材转换为 SDR。");
        }
        if (audioTrack.HasValue && !streams.Any(stream => stream.Index == audioTrack && !stream.Video))
        {
            throw new InvalidDataException("找不到所选的音频轨道。");
        }

        var channels = 0;
        if (audioTrack is { } audio)
        {
            using var extractor = new MediaExtractor();
            extractor.SetDataSource(source);
            using var format = extractor.GetTrackFormat(audio);
            channels = Math.Max(1, MediaStreams.Integer(format, MediaFormat.KeyChannelCount));
        }
        var settings = new VideoBurnInSettings(options, video, channels);
        var selectedAudio = settings.Mute ? null : audioTrack;
        var destination = Path.Combine(jobDirectory, "output.mp4");
        if (File.Exists(destination))
        {
            throw new IOException("导出的文件已存在。");
        }

        var temporary = Path.Combine(jobDirectory, $".export-{Guid.NewGuid():N}.mp4");
        var remux = Path.Combine(jobDirectory, $".streams-{Guid.NewGuid():N}.mp4");
        try
        {
            var needsSelection = streams.Count(stream => stream.Video) > 1 || selectedAudio.HasValue && streams.Count(stream => !stream.Video) > 1;
            var selected = needsSelection
                ? await Task.Run(() => MediaStreams.Select(source, streams, videoTrack, selectedAudio, remux, token), token).ConfigureAwait(false)
                : source;
            var snapshot = await File.ReadAllBytesAsync(Path.Combine(jobDirectory, "project.aeginext"), token).ConfigureAwait(false);
            using var core = new MobileEngineSession();
            var state = EngineJson.Object(core.Open(snapshot));
            core.Query(EngineJson.Bytes(new JsonObject { ["kind"] = "state", ["directory"] = Path.Combine(jobDirectory, "library") }));
            var origin = EngineJson.Seconds(state["media"]?["playbackOrigin"]);
            async Task Encode(bool bufferInput)
            {
                var overlay = new ExportFrameOverlay(core, jobDirectory, state["width"]!.GetValue<int>(), state["height"]!.GetValue<int>(), origin);
                try
                {
                    await TransformAsync(context, selected, temporary, settings, selectedAudio.HasValue ? channels : 0,
                        overlay, progress, token, bufferInput).ConfigureAwait(false);
                }
                finally
                {
                    overlay.Close();
                }
            }
            try
            {
                await Encode(false).ConfigureAwait(false);
            }
            catch (IOException error) when (!settings.Hardware && error.InnerException is ExportException failure && IsVideoEncoderFailure(failure))
            {
                token.ThrowIfCancellationRequested();
                File.Delete(temporary);
                await Encode(true).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            CheckOutput(temporary, settings, selectedAudio.HasValue);
            File.Move(temporary, destination);
            progress.Report(1);
        }
        finally
        {
            File.Delete(remux);
            File.Delete(temporary);
        }
    }

    private static async Task TransformAsync(Context context, string source, string output, VideoBurnInSettings settings, int channels,
        ExportFrameOverlay overlay, IProgress<double> progress, CancellationToken token, bool bufferInput)
    {
        using var handler = new Handler(Looper.MainLooper!);
        using var listener = new VideoExportListener();
        using var holder = new ProgressHolder();
        Transformer? transformer = null;

        Task Main(Action action)
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!handler.Post(() =>
                {
                    try
                    {
                        action();
                        completed.SetResult();
                    }
                    catch (Exception error)
                    {
                        completed.SetException(error);
                    }
                }))
            {
                completed.TrySetException(new InvalidOperationException("无法运行视频编码任务。"));
            }
            return completed.Task;
        }

        try
        {
            await Main(() =>
            {
                token.ThrowIfCancellationRequested();
                if (settings.Hardware && !HasHardwareEncoder())
                {
                    throw new InvalidOperationException("当前设备没有可用的 H.264 硬件编码器。");
                }

                var encoders = new DefaultEncoderFactory.Builder(context)
                    .SetEnableFallback(false)!
                    .SetRequestedVideoEncoderSettings(new VideoEncoderSettings.Builder().SetBitrate(settings.VideoBitrate)!.Build())!
                    .SetRequestedAudioEncoderSettings(new AudioEncoderSettings.Builder().SetBitrate(settings.AudioBitrate)!.Build())!
                    .Build()!;
                var effects = new Effects(AudioEffects(channels),
                    [Presentation.CreateForWidthAndHeight(settings.Width, settings.Height, Presentation.LayoutScaleToFit)!,
                     new OverlayEffect([overlay])]);
                using var file = new Java.IO.File(source);
                var item = new EditedMediaItem.Builder(MediaItem.FromUri(Android.Net.Uri.FromFile(file)!)!)
                    .SetRemoveAudio(channels == 0)!.SetEffects(effects)!.Build()!;
                var builder = new Transformer.Builder(context).SetLooper(Looper.MainLooper!)!
                    .SetVideoMimeType("video/avc")!.SetAudioMimeType("audio/mp4a-latm")!
                    .AddListener(listener)!;
                if (settings.VideoDurationUs > 0)
                {
                    builder.SetMuxerFactory(new DefaultMuxer.Factory().SetVideoDurationUs(settings.VideoDurationUs));
                }
                if (bufferInput)
                {
                    builder.ExperimentalSetMaxFramesInEncoder(1);
                    builder.SetEncoderFactory(new OpenH264EncoderFactory(encoders, settings.VideoBitrate));
                }
                else
                {
                    builder.SetEncoderFactory(encoders);
                }
                transformer = builder.Build()!;
                transformer.Start(item, output);
            }).ConfigureAwait(false);

            while (!listener.Completion.Task.IsCompleted)
            {
                await Task.WhenAny(listener.Completion.Task, Task.Delay(180, token)).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (overlay.Failure is { } failure)
                {
                    throw new IOException("无法渲染压制字幕。", failure);
                }
                if (!listener.Completion.Task.IsCompleted)
                {
                    await Main(() =>
                    {
                        if (!listener.Completion.Task.IsCompleted && transformer!.GetProgress(holder) == Transformer.ProgressStateAvailable)
                        {
                            progress.Report(Math.Clamp(holder.Progress / 100.0, 0, 0.99));
                        }
                    }).ConfigureAwait(false);
                }
            }
            var result = await listener.Completion.Task.ConfigureAwait(false);
            if (overlay.Failure is { } frameError)
            {
                throw new IOException("无法渲染压制字幕。", frameError);
            }
            if (settings.Hardware && (string.IsNullOrEmpty(result.VideoEncoderName) || !HasHardwareEncoder(result.VideoEncoderName)))
            {
                throw new InvalidOperationException("系统未使用请求的 H.264 硬件编码器。");
            }
        }
        catch
        {
            if (transformer is not null && !listener.Completion.Task.IsCompleted)
            {
                await Main(transformer.Cancel).ConfigureAwait(false);
            }
            throw;
        }
        finally
        {
            transformer?.Dispose();
        }
    }

    private static bool IsVideoEncoderFailure(ExportException error)
    {
        if (error.ErrorCode is not (ExportException.ErrorCodeEncoderInitFailed or ExportException.ErrorCodeEncodingFailed
            or ExportException.ErrorCodeEncodingFormatUnsupported))
        {
            return false;
        }
        var reference = error.JniPeerMembers.InstanceFields.GetObjectValue("codecInfo.Landroidx/media3/transformer/ExportException$CodecInfo;", error);
        using var info = Java.Lang.Object.GetObject<ExportException.CodecInfo>(reference.Handle, global::Android.Runtime.JniHandleOwnership.TransferLocalRef);
        return info is { IsVideo: true, IsDecoder: false };
    }

    private static List<IAudioProcessor> AudioEffects(int channels)
    {
        var processors = new List<IAudioProcessor>();
        if (channels > 2)
        {
            var mixing = new ChannelMixingAudioProcessor();
            mixing.PutChannelMixingMatrix(ChannelMixingMatrix.CreateForConstantPower(channels, 2));
            processors.Add(mixing);
        }
        if (channels > 0)
        {
            var resampler = new SonicAudioProcessor();
            resampler.SetOutputSampleRateHz(48_000);
            processors.Add(resampler);
        }
        return processors;
    }

    private static bool HasHardwareEncoder(string? name = null)
    {
        using var codecs = new MediaCodecList(MediaCodecListKind.RegularCodecs);
        return codecs.GetCodecInfos()!.Any(codec => codec.IsEncoder && codec.IsHardwareAccelerated
            && (name is null || codec.Name == name || codec.CanonicalName == name)
            && codec.GetSupportedTypes()!.Contains("video/avc", StringComparer.OrdinalIgnoreCase));
    }

    private static void CheckOutput(string path, VideoBurnInSettings settings, bool expectAudio)
    {
        var streams = MediaStreams.Inspect(path);
        var video = streams.Single(stream => stream.Video);
        var dimensions = video.Rotation is 90 or 270 ? (video.Height, video.Width) : (video.Width, video.Height);
        if (video.Mime != "video/avc" || video.Hdr || dimensions != (settings.Width, settings.Height)
            || (expectAudio ? streams.Count != 2 || streams.All(stream => stream.Mime != "audio/mp4a-latm") : streams.Count != 1))
        {
            throw new InvalidDataException("编码输出与所选视频尺寸、编码格式或音轨不匹配。");
        }
    }
}
