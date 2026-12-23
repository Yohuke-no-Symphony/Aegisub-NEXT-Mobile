using Android.App;
using AegiNext.Mobile.Engine;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private CancellationTokenSource? mediaSelection;

    public Task<string> ReadVideoTimingIndex(CancellationToken token)
    {
        if (mediaFile is not { } source || videoIndex is not { } track)
        {
            throw new IOException("当前工程没有可读取的视频轨道。");
        }
        var offset = EditingTimestamp.From(state["media"]?["playbackOrigin"]);
        return Task.Run(() => MediaTimingIndex.Read(source, track, offset, token), token);
    }

    private async Task ChooseMedia(Uri uri)
    {
        using var selection = BeginMediaSelection();
        var token = selection.Token;
        var tree = treeUri is null ? null : Uri.Parse(treeUri);
        var directory = projectDirectory;
        var name = documents.Name(uri);
        var scratch = Path.Combine(activity.CacheDir!.AbsolutePath, $"picked-media-{Guid.NewGuid():N}{Path.GetExtension(name)}");
        try
        {
            var target = await Task.Run(() => documents.ProjectAssetPath(uri, tree, directory) ??
                Path.Combine(documents.DirectoryFor(uri), name), token);
            await documents.CopyToStage(uri, scratch, token);
            await ReviewMedia(scratch, name, target, choose: true, media.Position, token);
        }
        finally
        {
            if (selectedFile != scratch)
            {
                File.Delete(scratch);
            }
            CompleteMediaSelection(selection);
        }
    }

    private async Task RestoreMedia(string? last, double position)
    {
        if (state["media"] is not JsonObject reference)
        {
            media.Seek(position);
            return;
        }
        var relative = (string?)reference["relativePath"];
        var local = !string.IsNullOrEmpty(relative) ? Path.GetFullPath(relative, projectDirectory) : null;
        if (local is not null && !local.StartsWith(projectDirectory + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            local = null;
        }
        var path = new[] { local, (string?)reference["externalPath"], last }.FirstOrDefault(File.Exists);
        if (path is null)
        {
            mediaIssue = L("请重新关联工程媒体或授权工程文件夹。");
            media.Seek(position);
            Refresh();
            return;
        }
        try
        {
            await SelectMedia(path, false, position);
        }
        catch (Exception error) when (error is IOException or Java.IO.IOException or Java.Lang.IllegalArgumentException)
        {
            mediaIssue = L(error.Message);
            media.Seek(position);
            Refresh();
        }
    }

    private async Task SelectMedia(string path, bool choose, double position)
    {
        using var selection = BeginMediaSelection();
        try
        {
            await ReviewMedia(path, Path.GetFileName(path), target: null, choose, position, selection.Token);
        }
        finally
        {
            CompleteMediaSelection(selection);
        }
    }

    private CancellationTokenSource BeginMediaSelection()
    {
        CancelMediaSelection();
        mediaSelection = new();
        return mediaSelection;
    }

    private void CompleteMediaSelection(CancellationTokenSource selection)
    {
        if (ReferenceEquals(mediaSelection, selection))
        {
            mediaSelection = null;
        }
    }

    private void CancelMediaSelection()
    {
        mediaSelection?.Cancel();
        mediaSelection = null;
    }

    private async Task ReviewMedia(string path, string name, string? target, bool choose, double position, CancellationToken token)
    {
        var (streams, duration) = await Task.Run(() =>
        {
            var options = MediaStreams.Inspect(path);
            return (options, MediaStreams.ContainerDuration(path, options));
        }, token);
        token.ThrowIfCancellationRequested();
        if (streams.Count == 0)
        {
            throw new InvalidDataException("文件中没有可播放的音视频流。");
        }
        var videos = streams.Where(stream => stream.Video).ToList();
        var audios = streams.Where(stream => !stream.Video).ToList();
        var reference = state["media"];
        var video = reference is null ? videos.FirstOrDefault()?.Index : (int?)reference["videoStreamIndex"];
        var audio = reference is null ? audios.FirstOrDefault()?.Index : (int?)reference["audioStreamIndex"];
        if (choose)
        {
            await new MediaStreamSelectionPanel(new(activity, this)).Show(name, mediaIssue, streams, video, audio,
                (selectedVideo, selectedAudio) => ConnectMedia(path, target, streams, selectedVideo, selectedAudio, true, PositionSeconds,
                    duration, token), token);
            return;
        }
        await ConnectMedia(path, target, streams, video, audio, false, position, duration, token);
    }

    private async Task ConnectMedia(string path, string? target, IReadOnlyList<MediaStreamInfo> streams, int? video, int? audio,
        bool bind, double position, double duration, CancellationToken token)
    {
        var videoStream = streams.FirstOrDefault(stream => stream.Video && stream.Index == video);
        if ((video is not null && videoStream is null) || (audio is not null && !streams.Any(stream => !stream.Video && stream.Index == audio)))
        {
            throw new IOException("找不到工程引用的音视频流，请重新关联。");
        }
        var temporary = Path.Combine(activity.CacheDir!.AbsolutePath, $"streams-{Guid.NewGuid():N}.mp4");
        PreparedMediaPlayback? prepared = null;
        string? created = null;
        string? destinationStage = null;
        var committed = false;
        try
        {
            var (selection, frameTimes) = await Task.Run(() =>
            {
                var selected = MediaStreams.Select(path, streams, video, audio, temporary, token);
                return (selected, videoStream is null ? [] : MediaTimingIndex.ReadFrameTimes(selected, token));
            }, token);
            var absolutePosition = Math.Max(0, bind ? position + Origin : position);
            var selectedDuration = streams.Where(stream => stream.Index == video || stream.Index == audio)
                .Select(stream => stream.DurationUs / 1_000_000d).DefaultIfEmpty().Max();
            var decoderPosition = selectedDuration > 0 ? Math.Min(absolutePosition, selectedDuration) : absolutePosition;
            prepared = await media.Prepare(selection, videoStream, audio is not null, decoderPosition, frameTimes, token);
            if (duration <= 0)
            {
                duration = prepared.Player.Duration / 1000d;
                if (duration <= 0)
                {
                    throw new IOException("文件中没有可播放的音视频流。");
                }
            }
            var (source, needsCopy) = target is null ? (path, false) : await ResolveMediaDestination(path, target, token);
            if (needsCopy)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(source)!);
                destinationStage = source + $".{Guid.NewGuid():N}.tmp";
                await using var input = File.OpenRead(path);
                await using var output = new FileStream(destinationStage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
                await input.CopyToAsync(output, token);
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            if (bind && projectBusy)
            {
                throw new OperationCanceledException();
            }
            if (destinationStage is not null)
            {
                File.Move(destinationStage, source);
                destinationStage = null;
                created = source;
            }
            if (bind)
            {
                var command = new JsonObject
                {
                    ["kind"] = "bindMedia",
                    ["path"] = source,
                    ["projectPath"] = Path.Combine(projectDirectory, "project.aeginext"),
                    ["audioOnly"] = video is null,
                    ["hasAudio"] = audio is not null,
                    ["videoStreamIndex"] = video,
                    ["audioStreamIndex"] = audio
                };
                Scope(command);
                state = EngineJson.Object(core.Command(EngineJson.Bytes(command)));
                dirty = true;
            }
            var previous = selectedFile;
            var oldSource = mediaFile;
            if (oldSource != source || audioIndex != audio || target is not null ||
                audio is { } streamIndex && audioPcm?.Matches(source, streamIndex, duration) != true)
            {
                ResetTimingAnalysis();
                ResetAudioAnalysis();
            }
            mediaFile = source;
            selectedFile = selection;
            videoIndex = video;
            audioIndex = audio;
            mediaStreamCount = streams.Count;
            mediaFrameRate = videoStream?.FrameRate ?? 0;
            TimelineSelection = null;
            media.Load(prepared, absolutePosition, duration);
            prepared = null;
            committed = true;
            if (previous is not null && previous != oldSource && previous != selection)
            {
                File.Delete(previous);
            }
            mediaIssue = null;
            SaveDraft();
            Refresh();
            if (audio is { } selectedAudio)
            {
                audioPcm ??= new(source, selectedAudio, duration, activity.CacheDir!.AbsolutePath, AudioAnalysis.Decode,
                    message => global::Android.Util.Log.Info("AegiNextPerf", message));
                BeginAudioAnalysis();
            }
            if (AndroidWorkspacePreferences.IsKoumoriSnapEnabled(preferences))
            {
                BeginTimingIfNeeded();
            }
        }
        finally
        {
            if (prepared is not null)
            {
                media.Release(prepared);
            }
            if (!committed && created is not null)
            {
                File.Delete(created);
            }
            if (destinationStage is not null)
            {
                File.Delete(destinationStage);
            }
            if (selectedFile != temporary)
            {
                File.Delete(temporary);
            }
        }
    }

    private static Task<(string Path, bool NeedsCopy)> ResolveMediaDestination(string stage, string target, CancellationToken token)
    {
        return Task.Run(async () =>
        {
            if (!File.Exists(target))
            {
                return (target, true);
            }
            await using var existing = File.OpenRead(target);
            await using var incoming = File.OpenRead(stage);
            if (existing.Length == incoming.Length)
            {
                var original = await SHA256.HashDataAsync(existing, token);
                var replacement = await SHA256.HashDataAsync(incoming, token);
                if (original.AsSpan().SequenceEqual(replacement))
                {
                    return (target, false);
                }
            }
            return (Path.Combine(Path.GetDirectoryName(target)!, $"media-{Guid.NewGuid():N}", Path.GetFileName(target)), true);
        }, token);
    }

    private Task StepFrame(int frames)
    {
        if (frames == 0)
        {
            return Task.CompletedTask;
        }
        media.Pause();
        if (!media.TryStepFrame(frames))
        {
            var frameRate = mediaFrameRate > 0 ? mediaFrameRate : EngineJson.Seconds(state["frameRate"]);
            Seek(PositionSeconds + frames / (frameRate > 0 ? frameRate : 30));
        }
        PersistWorkspacePosition(PositionSeconds);
        return Task.CompletedTask;
    }

    private void ResetTimingAnalysis()
    {
        if (timingWork is not null && currentTimingTask is { } job && job.Text("state") == "running")
        {
            job["state"] = "cancelling";
        }
        timingWork?.Cancel();
        timingWork = null;
        currentTimingTask = null;
        ClearSpeechInput();
        StopIsolatedAudio();
        SpeechReview.Reset();
        alignment = null;
        snapBoundaries = new();
    }

    private void BeginTimingIfNeeded()
    {
        if (mediaFile is not null && audioIndex.HasValue && snapBoundaries.Count == 0)
        {
            Guard(AnalyzeTiming);
        }
    }

    private async Task AnalyzeTiming()
    {
        if (disposed || timingWork is not null)
        {
            return;
        }
        EnsureSpeechDraftsCommitted?.Invoke();
        if (mediaFile is not { } source || audioPcm is not { } pcm)
        {
            throw new IOException("请先选择含音频的媒体。");
        }
        var cancellation = new CancellationTokenSource();
        timingWork = cancellation;
        var job = NewAnalysisTask("koumori", source, pcm);
        currentTimingTask = job;
        var token = cancellation.Token;
        job["requestedBackend"] = Device("koumori");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var started = DateTime.UtcNow;
        try
        {
            Refresh();
            var progress = AnalysisProgress(job);
            if (preferences.At("Koumori.Enabled")?.GetValue<bool>() == false)
            {
                throw new InvalidOperationException("请先启用 Koumori。");
            }
            var (temp, results) = await TimingPrediction(pcm, true, progress, token);
            if (!ReferenceEquals(pcm, audioPcm) || !ReferenceEquals(cancellation, timingWork))
            {
                throw new OperationCanceledException();
            }
            job["backend"] = results["backend"]?.DeepClone();
            job["requestedBackend"] = results["requestedBackend"]?.DeepClone();
            job["fallbackReason"] = results["fallbackReason"]?.DeepClone();
            job["encoderProfile"] = results["encoderProfile"]?.DeepClone();
            job["timingsMilliseconds"] = results["timingsMilliseconds"]?.DeepClone();
            job["encoderVariant"] = results["encoderVariant"]?.DeepClone();
            job["reusedSession"] = results["reusedSession"]?.DeepClone();
            var rate = (int?)results["sampleRate"] ?? AudioAnalysis.SAMPLE_RATE;
            var boundaries = new JsonObject();
            foreach (var kind in new[] { "start", "end" })
            {
                var times = (results["boundaries"]?.AsArray() ?? []).Where(node => (string?)node?["kind"] == kind)
                    .Select(node => (double)node!["sample"]! / rate - Origin).Order();
                boundaries[kind] = new JsonArray(times.Select(time => (JsonNode?)JsonValue.Create(time)).ToArray());
            }
            var candidates = new JsonArray((results["segments"]?.AsArray() ?? []).Select(node => (JsonNode?)new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(),
                ["start"] = (double)node!["startSample"]! / rate - Origin,
                ["end"] = (double)node["endSample"]! / rate - Origin,
                ["score"] = node["score"]?.DeepClone()
            }).ToArray());
            CompleteSpeechReview(job, new() { ["mode"] = "timing" }, candidates);
            snapBoundaries = boundaries;
            job["state"] = "completed";
            job["progress"] = 1;
            global::Android.Util.Log.Info("AegiNextPerf", $"koumori_ready source={pcm.Id} elapsed_ms={elapsed.ElapsedMilliseconds}");
            global::Android.Util.Log.Info("AegiNextPerf", $"koumori_backend backend={results.Text("backend", "cpu")} requested={results.Text("requestedBackend")} reused={results["reusedSession"]} variant={results["encoderVariant"]} timings={results["timingsMilliseconds"]} profile={results["encoderProfile"]} fallback={results["fallbackReason"]}");
            if (koumoriDiagnostics)
            {
                await SaveKoumoriDiagnosticsAsync(job.Text("id"), temp, results, started, token);
            }
        }
        catch (OperationCanceledException)
        {
            job["state"] = "cancelled";
        }
        catch (Exception error)
        {
            job["state"] = "failed";
            job["message"] = error.GetBaseException().Message;
        }
        finally
        {
            if (ReferenceEquals(cancellation, timingWork))
            {
                timingWork = null;
            }
            cancellation.Dispose();
            if (!disposed)
            {
                Refresh();
            }
        }
    }

    private async Task SaveKoumoriDiagnosticsAsync(string id, string pcm, JsonObject result, DateTime started,
        CancellationToken token)
    {
        try
        {
            var external = activity.GetExternalFilesDir("koumori-diagnostics")?.AbsolutePath;
            if (external is null)
            {
                return;
            }
            var directory = Directory.CreateDirectory(Path.Combine(external, id)).FullName;
            await using var stream = File.OpenRead(pcm);
            var copy = result.DeepClone().AsObject();
            copy["pcmSha256"] = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
            await File.WriteAllBytesAsync(Path.Combine(directory, "prediction.json"), EngineJson.Bytes(copy), token);
            if (result.Text("encoderProfile") is { Length: > 0 } profile && File.Exists(profile))
            {
                await CopyDiagnosticAsync(profile, Path.Combine(directory, "encoder-profile.json"), token);
                var cache = Path.GetDirectoryName(profile)!;
                foreach (var trace in Directory.EnumerateFiles(cache, "qnn-*.csv").Where(file => File.GetLastWriteTimeUtc(file) >= started))
                {
                    await CopyDiagnosticAsync(trace, Path.Combine(directory, Path.GetFileName(trace)), token);
                }
            }
            global::Android.Util.Log.Info("AegiNextPerf", $"koumori_diagnostics={directory}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            global::Android.Util.Log.Warn("AegiNextKoumori", $"Diagnostic export unavailable: {error.Message}");
        }
    }

    private static async Task CopyDiagnosticAsync(string source, string destination, CancellationToken token)
    {
        // Create external diagnostics with the destination's normal permissions instead of copying private cache permissions.
        await using var input = File.OpenRead(source);
        await using var output = File.Create(destination);
        await input.CopyToAsync(output, token);
    }

    private void CompleteSpeechReview(JsonObject job, JsonObject options, JsonArray results)
    {
        if (disposed || !ReferenceEquals(job, currentTimingTask) || job.Text("resource") != audioPcm?.Id)
        {
            throw new OperationCanceledException();
        }
        EnsureSpeechDraftsCommitted?.Invoke();
        SpeechReview.Bind(state);
        if (options.Text("mode") == "speakers")
        {
            StopIsolatedAudio();
        }
        SpeechReview.Complete(job["speechRevision"]!.GetValue<long>(), options, results, L("说话人"));
    }

    private JsonObject ApplyTiming(JsonObject options)
    {
        EnsureSpeechDraftsCommitted?.Invoke();
        var mode = options.Text("mode", "timing");
        SpeechReview.Bind(state);
        if (projectBusy || audioPcm == null || timingWork != null || options.Text("projectId") != state.Text("id") ||
            options["revision"]?.GetValue<long>() != SpeechReview.Revision)
        {
            throw new InvalidOperationException("语音分析结果已过期，请重新分析。");
        }
        var intervals = SpeechReview.Intervals(mode, media.Duration - Origin);
        var result = Execute(new()
        {
            ["kind"] = "applyKoumoriTiming", ["projectId"] = state.Text("id"),
            ["name"] = mode == "transcription" ? "Whisper" : "Koumori", ["intervals"] = intervals
        });
        if (result["tracks"] != null && !result.Flag("clipEditRejected"))
        {
            SpeechReview.MarkApplied(mode, intervals);
        }
        return result;
    }

    private global::Android.Media.MediaPlayer? isolatedAudio;

    private void AuditionIsolatedAudio(string candidateId)
    {
        var path = SpeechReview.Items("speakers").FirstOrDefault(row => row.Id == candidateId)?.AudioPath;
        if (!SpeechReview.Current("speakers") || !File.Exists(path))
        {
            throw new InvalidOperationException("分离音频不可用。");
        }
        StopIsolatedAudio();
        media.Pause();
        var player = new global::Android.Media.MediaPlayer();
        isolatedAudio = player;
        try
        {
            player.SetDataSource(path);
            player.Prepared += (_, _) =>
            {
                if (player == isolatedAudio)
                {
                    player.Start();
                }
            };
            player.Completion += (_, _) =>
            {
                if (player == isolatedAudio)
                {
                    StopIsolatedAudio();
                }
            };
            player.Error += (_, e) =>
            {
                e.Handled = true;
                if (player == isolatedAudio)
                {
                    StopIsolatedAudio();
                    ShowError(new IOException("分离音频不可用。"));
                }
            };
            player.PrepareAsync();
        }
        catch
        {
            StopIsolatedAudio();
            throw;
        }
    }

    private void StopIsolatedAudio()
    {
        var player = isolatedAudio;
        isolatedAudio = null;
        player?.Release();
        player?.Dispose();
    }

    private async Task QueueVideo(JsonObject options)
    {
        if (mediaFile is null || videoIndex is null)
        {
            throw new IOException("视频压制需要视频轨道。");
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            activity.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != global::Android.Content.PM.Permission.Granted)
        {
            var notices = activity.GetSharedPreferences("export", global::Android.Content.FileCreationMode.Private)!;
            if (!notices.GetBoolean("notificationRequested", false))
            {
                notices.Edit()!.PutBoolean("notificationRequested", true)!.Apply();
                activity.RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 4102);
            }
        }
        var id = Guid.NewGuid().ToString("N");
        var folder = VideoJobStore.Folder(activity, id);
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var source = mediaFile;
        var job = new JsonObject
        {
            ["id"] = id, ["kind"] = "video", ["title"] = state.Text("projectDisplayName", state.Text("name", "AegiNext")),
            ["source"] = source, ["video"] = videoIndex, ["audio"] = audioIndex, ["options"] = options.DeepClone(),
            ["resource"] = projectUri ?? DraftFile, ["recoveryResource"] = DraftFile, ["projectId"] = state.Text("id"), ["state"] = "preparing",
            ["progress"] = 0d, ["started"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["retryable"] = false
        };
        if (!VideoJobStore.TryReserve(activity, job, preparation: cancellation))
        {
            return;
        }
        try
        {
            var request = new JsonObject
            {
                ["kind"] = "freezeExport",
                ["target"] = folder,
                ["projectDirectory"] = projectDirectory,
                ["directory"] = library,
                ["ids"] = (options["ids"] ?? visible)?.DeepClone()
            };
            var project = core.Query(EngineJson.Bytes(request));
            await File.WriteAllBytesAsync(Path.Combine(folder, "project.aeginext"), project, token);
            using var input = File.OpenRead(source);
            job["sha256"] = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
            token.ThrowIfCancellationRequested();
            job["state"] = "queued";
            job["retryable"] = true;
            VideoJobStore.Save(folder, job);
            ExportService.Start(activity, id);
        }
        catch (System.OperationCanceledException)
        {
            VideoJobStore.State(folder, "cancelled");
        }
        catch (Exception error)
        {
            VideoJobStore.State(folder, "failed", message: error.GetBaseException().Message);
        }
        finally
        {
            VideoJobStore.EndPreparing(id);
        }
        Refresh();
    }

    private void HandleTask(string action, string id)
    {
        if (analysisTasks.OfType<JsonObject>().FirstOrDefault(row => row.Text("id") == id) is { } task)
        {
            if (action == "taskCancel")
            {
                if (ReferenceEquals(task, currentTimingTask) && timingWork is not null)
                {
                    task["state"] = "cancelling";
                    timingWork?.Cancel();
                }
                else if (ReferenceEquals(task, currentAudioTask) && audioWork is not null)
                {
                    task["state"] = "cancelling";
                    audioWork.Cancel();
                }
                TasksChanged?.Invoke();
            }
            else if (action == "taskDelete")
            {
                analysisTasks.Remove(task);
                Changed?.Invoke();
            }
            else if (task.Flag("retryable") && task.Text("resource") == audioPcm?.Id)
            {
                if (task.Text("kind") == "audio")
                {
                    BeginAudioAnalysis();
                }
                else if (task["speechOptions"] is JsonObject options)
                {
                    if (options.Text("mode") == "fill" && task["speechRevision"]?.GetValue<long>() != SpeechReview.Revision)
                    {
                        throw new InvalidOperationException("语音分析结果已过期，请重新分析。");
                    }
                    Guard(() => AnalyzeSpeech(options.DeepClone().AsObject()));
                }
                else
                {
                    Guard(AnalyzeTiming);
                }
            }
        }
        else
        {
            var folder = VideoJobStore.Folder(activity, id);
            if (action == "taskCancel")
            {
                var state = VideoJobStore.Read(folder).Text("state");
                if (state is "preparing" or "queued" or "running")
                {
                    VideoJobStore.State(folder, "cancelling");
                    if (!VideoJobStore.CancelPreparing(id))
                    {
                        ExportService.Cancel(id);
                    }
                }
            }
            else if (!ExportService.IsActive(id))
            {
                var job = VideoJobStore.Read(folder);
                var state = job.Text("state");
                if (VideoJobStore.IsActive(state))
                {
                    return;
                }
                if (action == "taskDelete")
                {
                    VideoJobStore.DeleteInactive(activity, id);
                }
                else
                {
                    if (state is not ("failed" or "cancelled" or "interrupted") || !job.Flag("retryable", true))
                    {
                        throw new IOException("请重新开始压制。");
                    }
                    job["state"] = "queued";
                    job["progress"] = 0d;
                    job["message"] = null;
                    if (VideoJobStore.TryReserve(activity, job, state))
                    {
                        ExportService.Start(activity, id);
                    }
                }
            }
        }
        Refresh();
    }

    private Task SaveVideo(Uri uri, JsonObject options) => Task.Run(() =>
    {
        using var stream = File.OpenRead(VideoJobStore.CompletedOutput(activity, options.Text("id")));
        documents.Write(uri, stream.CopyTo);
    });

    private void ShareVideo(string id)
    {
        var file = VideoJobStore.CompletedOutput(activity, id);
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, activity.PackageName + ".exports", new Java.IO.File(file));
        using var send = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
        send.SetType("video/mp4");
        send.PutExtra(global::Android.Content.Intent.ExtraStream, uri);
        send.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission);
        activity.StartActivity(global::Android.Content.Intent.CreateChooser(send, L("存储或分享影片")));
    }

    private async Task RelinkJob(Uri uri, JsonObject options)
    {
        var id = options.Text("id");
        var folder = VideoJobStore.Folder(activity, id);
        var job = VideoJobStore.Read(folder);
        if (authorizingVideoJob is not null || job.Text("state") != "needsMedia")
        {
            return;
        }
        authorizingVideoJob = id;
        try
        {
            Refresh();
            var path = await Task.Run(() => documents.LocalCopy(uri));
            using var stream = File.OpenRead(path);
            if (Convert.ToHexString(await SHA256.HashDataAsync(stream)) != (string?)job["sha256"])
            {
                throw new IOException("请选择提交压制时的源素材。");
            }
            job["source"] = path;
            job["state"] = "queued";
            job["progress"] = 0d;
            job["message"] = null;
            if (VideoJobStore.TryReserve(activity, job, "needsMedia"))
            {
                ExportService.Start(activity, id);
            }
        }
        finally
        {
            authorizingVideoJob = null;
            if (!disposed)
            {
                Refresh();
            }
        }
    }
}
