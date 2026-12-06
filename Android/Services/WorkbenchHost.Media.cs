using Android.App;
using AegiNext.Mobile.Engine;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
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
        var tree = treeUri is null ? null : Uri.Parse(treeUri);
        var directory = projectDirectory;
        var generation = documentGeneration;
        var destination = await Task.Run(() => documents.LocalAsset(uri, tree, directory));
        if (documentGeneration != generation || disposed)
        {
            return;
        }
        await SelectMedia(destination, true, media.Position);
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
        var generation = ++mediaGeneration;
        var project = documentGeneration;
        var streams = await Task.Run(() => MediaStreams.Inspect(path));
        if (streams.Count == 0)
        {
            throw new InvalidDataException("文件中没有可播放的音视频流。");
        }
        var videos = streams.Where(stream => stream.Video).ToList();
        var audios = streams.Where(stream => !stream.Video).ToList();
        int? video = choose ? (path == mediaFile ? videoIndex : videos.FirstOrDefault()?.Index) : (int?)state["media"]?["videoStreamIndex"];
        int? audio = choose ? (path == mediaFile ? audioIndex : audios.FirstOrDefault()?.Index) : (int?)state["media"]?["audioStreamIndex"];
        if (generation != mediaGeneration || project != documentGeneration || disposed)
        {
            return;
        }
        if (choose)
        {
            await new MediaStreamSelectionPanel(new(activity, this)).Show(path, mediaIssue, streams, video, audio,
                (selectedVideo, selectedAudio) => ConnectMedia(path, streams, selectedVideo, selectedAudio, true, position, generation, project));
            return;
        }
        await ConnectMedia(path, streams, video, audio, false, position, generation, project);
    }

    private async Task ConnectMedia(string path, IReadOnlyList<MediaStreamInfo> streams, int? video, int? audio, bool bind,
        double position, int generation, int project)
    {
        if (video is not null && !streams.Any(s => s.Video && s.Index == video) ||
            audio is not null && !streams.Any(s => !s.Video && s.Index == audio))
        {
            throw new IOException("找不到工程引用的音视频流，请重新关联。");
        }
        var temporary = Path.Combine(activity.CacheDir!.AbsolutePath, $"streams-{Guid.NewGuid():N}.mp4");
        string? selection = null;
        try
        {
            selection = await Task.Run(() => MediaStreams.Select(path, streams, video, audio, temporary, CancellationToken.None));
            if (generation != mediaGeneration || project != documentGeneration || disposed)
            {
                return;
            }
            if (bind)
            {
                Execute(new()
                {
                    ["kind"] = "bindMedia",
                    ["path"] = path,
                    ["projectPath"] = Path.Combine(projectDirectory, "project.aeginext"),
                    ["audioOnly"] = video is null,
                    ["hasAudio"] = audio is not null,
                    ["videoStreamIndex"] = video,
                    ["audioStreamIndex"] = audio
                });
            }
            if (mediaFile != path || audioIndex != audio)
            {
                timingWork?.Cancel();
                candidates = [];
                snapBoundaries = new();
            }
            var previous = selectedFile;
            var oldSource = mediaFile;
            mediaFile = path;
            selectedFile = selection;
            videoIndex = video;
            audioIndex = audio;
            mediaStreamCount = streams.Count;
            mediaFrameRate = streams.FirstOrDefault(stream => stream.Index == video)?.FrameRate ?? 0;
            var duration = streams.Where(s => s.Index == video || s.Index == audio).Select(s => s.DurationUs / 1_000_000d).DefaultIfEmpty().Max();
            media.Load(selection, position, duration);
            if (previous is not null && previous != oldSource && previous != selection)
            {
                File.Delete(previous);
            }
            selection = null;
            mediaIssue = null;
            SaveDraft();
            Refresh();
            BeginWaveform(path, audio);
        }
        finally
        {
            if (selection is not null || selectedFile != temporary)
            {
                File.Delete(temporary);
            }
        }
    }

    private void BeginWaveform(string path, int? audio)
    {
        audioWork.Cancel();
        audioWork = new();
        pcmFile = null;
        if (audio is null)
        {
            return;
        }
        var key = $"{path}|{new FileInfo(path).Length}|{File.GetLastWriteTimeUtc(path).Ticks}|{audio}";
        var digest = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
        var file = Path.Combine(activity.CacheDir!.AbsolutePath, digest + ".48k.f32");
        var token = audioWork.Token;
        Guard(async () =>
        {
            if (!File.Exists(file))
            {
                var stage = file + Guid.NewGuid().ToString("N");
                try
                {
                    await Task.Run(() => AudioAnalysis.Decode(path, audio.Value, stage, _ => { }, token, AudioAnalysis.GRAPH_SAMPLE_RATE), token);
                    token.ThrowIfCancellationRequested();
                    File.Move(stage, file, true);
                }
                finally
                {
                    File.Delete(stage);
                }
            }
            token.ThrowIfCancellationRequested();
            pcmFile = file;
            Refresh();
        });
    }

    private async Task AnalyzeTiming()
    {
        if (mediaFile is null || audioIndex is null)
        {
            throw new IOException("请先选择含音频的媒体。");
        }
        timingWork?.Cancel();
        var cancellation = new CancellationTokenSource();
        timingWork = cancellation;
        var id = Guid.NewGuid().ToString("N");
        var job = new JsonObject { ["id"] = id, ["kind"] = "koumori", ["title"] = "Koumori 自动打轴", ["state"] = "running", ["progress"] = 0d };
        timingTasks.Insert(0, job);
        Refresh();
        var generation = mediaGeneration;
        var token = cancellation.Token;
        var temp = Path.Combine(activity.CacheDir!.AbsolutePath, id + ".f32");
        try
        {
            var source = mediaFile;
            var audio = audioIndex.Value;
            var last = -1d;
            var progress = new Progress<double>(v =>
            {
                if (!disposed && (string?)job["state"] == "running" && v - last >= 0.01)
                {
                    last = v;
                    job["progress"] = v;
                    Changed?.Invoke();
                }
            });
            var pcm = temp;
            await Task.Run(() => AudioAnalysis.Decode(source, audio, pcm, v => ((IProgress<double>)progress).Report(v * .12), token), token);
            var model = await Task.Run(() => OfflineModel.InstallAsync(activity, token), token);
            var predicted = await MobileKoumori.AnalyzeAsync(model, pcm, new FileInfo(pcm).Length / 4,
                new Progress<double>(v => ((IProgress<double>)progress).Report(.12 + .88 * v)), token);
            token.ThrowIfCancellationRequested();
            if (generation != mediaGeneration)
            {
                throw new OperationCanceledException();
            }
            var results = EngineJson.Object(predicted);
            var rate = (int?)results["sampleRate"] ?? AudioAnalysis.SAMPLE_RATE;
            snapBoundaries = new();
            foreach (var kind in new[] { "start", "end" })
            {
                var times = (results["boundaries"]?.AsArray() ?? []).Where(node => (string?)node?["kind"] == kind)
                    .Select(node => (double)node!["sample"]! / rate - Origin).Order();
                snapBoundaries[kind] = new JsonArray(times.Select(time => (JsonNode?)JsonValue.Create(time)).ToArray());
            }
            candidates = new JsonArray((results["segments"]?.AsArray() ?? []).Select(node => (JsonNode?)new JsonObject
            {
                ["start"] = (double)node!["startSample"]! / rate - Origin,
                ["end"] = (double)node["endSample"]! / rate - Origin,
                ["score"] = node["score"]?.DeepClone()
            }).ToArray());
            job["state"] = "completed";
            job["progress"] = 1;
        }
        catch (OperationCanceledException)
        {
            job["state"] = "cancelled";
        }
        catch (Exception error)
        {
            job["state"] = "failed";
            job["message"] = error.Message;
            throw;
        }
        finally
        {
            File.Delete(temp);
            if (!disposed)
            {
                Refresh();
            }
            if (ReferenceEquals(cancellation, timingWork))
            {
                timingWork = null;
            }
            cancellation.Dispose();
        }
    }

    private void ApplyTiming(JsonObject options)
    {
        if (options["projectId"]?.ToString() is { } expected && expected != (string?)state["id"] ||
            options["trackId"]?.ToString() is { } track && !state["tracks"]!.AsArray().Any(t => t?["id"]?.ToString() == track))
        {
            throw new InvalidOperationException("工程或目标轨道已改变，请重新预览打轴。");
        }
        var indices = options["indices"]?.AsArray().Select(n => (int)n!).ToHashSet();
        var intervals = new JsonArray();
        var edited = options["intervals"] as JsonArray;
        foreach (var (item, index) in (edited ?? candidates).Select((n, i) => (n, i)))
        {
            if (edited is not null || indices is null || indices.Contains(index))
            {
                intervals.Add(new JsonObject { ["start"] = EngineJson.Time((double)item!["start"]!), ["end"] = EngineJson.Time((double)item["end"]!) });
            }
        }
        Execute(new() { ["kind"] = "applyKoumoriTiming", ["projectId"] = state["id"]?.DeepClone(), ["name"] = "Koumori", ["intervals"] = intervals });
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
        Directory.CreateDirectory(folder);
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        VideoJobStore.BeginPreparing(id, cancellation);
        var source = mediaFile;
        var job = new JsonObject
        {
            ["id"] = id, ["kind"] = "video", ["title"] = state.Text("projectDisplayName", state.Text("name", "AegiNext")),
            ["source"] = source, ["video"] = videoIndex, ["audio"] = audioIndex, ["options"] = options.DeepClone(),
            ["resource"] = projectUri ?? DraftFile, ["recoveryResource"] = DraftFile, ["projectId"] = state.Text("id"), ["state"] = "preparing",
            ["progress"] = 0d, ["started"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["retryable"] = false
        };
        try
        {
            VideoJobStore.Save(folder, job);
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
        if (timingTasks.FirstOrDefault(row => (string?)row?["id"] == id) is { } timing)
        {
            if (action == "taskCancel")
            {
                timingWork?.Cancel();
            }
            else if (action == "taskDelete")
            {
                timingTasks.Remove(timing);
            }
            else
            {
                Guard(AnalyzeTiming);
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
                if (action == "taskDelete")
                {
                    Directory.Delete(folder, true);
                }
                else
                {
                    if (!VideoJobStore.Read(folder).Flag("retryable", true))
                    {
                        throw new IOException("请重新开始压制。");
                    }
                    VideoJobStore.State(folder, "queued");
                    ExportService.Start(activity, id);
                }
            }
        }
        Refresh();
    }

    private Task SaveVideo(Uri uri, JsonObject options) => Task.Run(() =>
    {
        var folder = VideoJobStore.Folder(activity, (string)options["id"]!);
        using var stream = File.OpenRead(Path.Combine(folder, "output.mp4"));
        documents.Write(uri, stream.CopyTo);
    });

    private void ShareVideo(string id)
    {
        var folder = VideoJobStore.Folder(activity, id);
        var job = VideoJobStore.Read(folder);
        var file = Path.Combine(folder, "output.mp4");
        if (job.Text("state") != "completed" || !File.Exists(file))
        {
            throw new IOException("视频尚未完成。");
        }
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, activity.PackageName + ".exports", new Java.IO.File(file));
        using var send = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
        send.SetType("video/mp4");
        send.PutExtra(global::Android.Content.Intent.ExtraStream, uri);
        send.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission);
        activity.StartActivity(global::Android.Content.Intent.CreateChooser(send, L("存储或分享影片")));
    }

    private async Task RelinkJob(Uri uri, JsonObject options)
    {
        var folder = VideoJobStore.Folder(activity, (string)options["id"]!);
        var job = VideoJobStore.Read(folder);
        var path = await Task.Run(() => documents.LocalCopy(uri));
        using var stream = File.OpenRead(path);
        if (Convert.ToHexString(await SHA256.HashDataAsync(stream)) != (string?)job["sha256"])
        {
            throw new IOException("请选择提交压制时的源素材。");
        }
        job["source"] = path;
        job["state"] = "queued";
        VideoJobStore.Save(folder, job);
        ExportService.Start(activity, (string)options["id"]!);
    }
}
