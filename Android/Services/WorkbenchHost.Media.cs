using Android.App;
using AegiNext.Mobile.Engine;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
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
            state["mediaIssue"] = "请重新关联工程媒体或授权工程文件夹。";
            media.Seek(position);
            Refresh();
            return;
        }
        await SelectMedia(path, false, position);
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
        int? video = choose ? videos.FirstOrDefault()?.Index : (int?)state["media"]?["videoStreamIndex"];
        int? audio = choose ? audios.FirstOrDefault()?.Index : (int?)state["media"]?["audioStreamIndex"];
        if (choose)
        {
            if (videos.Count > 0)
            {
                video = await SelectStream("视频流", videos, video);
            }
            if (audios.Count > 0)
            {
                audio = await SelectStream("音频流", audios, audio);
            }
        }
        if (video is not null && videos.All(s => s.Index != video) || audio is not null && audios.All(s => s.Index != audio))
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
            if (choose)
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
            var duration = streams.Where(s => s.Index == video || s.Index == audio).Select(s => s.DurationUs / 1_000_000d).DefaultIfEmpty().Max();
            media.Load(selection, position, duration);
            if (previous is not null && previous != oldSource && previous != selection)
            {
                File.Delete(previous);
            }
            selection = null;
            state.Remove("mediaIssue");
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

    private Task<int?> SelectStream(string title, List<MediaStreamInfo> choices, int? selected)
    {
        var result = new TaskCompletionSource<int?>();
        var labels = new[] { L("无") }.Concat(choices.Select(s => $"#{s.Index}  {s.Mime}  {s.Language}")).ToArray();
        var index = choices.FindIndex(item => item.Index == selected) + 1;
        var dialog = new AlertDialog.Builder(activity).SetTitle(L(title))!
            .SetSingleChoiceItems(labels, index, (_, e) => index = e.Which)!
            .SetNegativeButton(L("取消"), (_, _) => result.TrySetCanceled())!
            .SetPositiveButton(L("确定"), (_, _) => result.TrySetResult(index == 0 ? null : choices[index - 1].Index))!.Create()!;
        dialog.CancelEvent += (_, _) => result.TrySetCanceled();
        dialog.Show();
        return result.Task;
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
                    .Select(node => (double)node!["sample"]! / rate + Origin).Order();
                snapBoundaries[kind] = new JsonArray(times.Select(time => (JsonNode?)JsonValue.Create(time)).ToArray());
            }
            candidates = new JsonArray((results["segments"]?.AsArray() ?? []).Select(node => (JsonNode?)new JsonObject
            {
                ["start"] = (double)node!["startSample"]! / rate + Origin,
                ["end"] = (double)node["endSample"]! / rate + Origin,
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
        try
        {
            var source = mediaFile;
            var audio = audioIndex;
            var video = videoIndex;
            var title = (string?)state["name"] ?? "AegiNext";
            var request = new JsonObject
            {
                ["kind"] = "freezeExport",
                ["target"] = folder,
                ["projectDirectory"] = projectDirectory,
                ["directory"] = library,
                ["ids"] = (options["ids"] ?? visible)?.DeepClone()
            };
            var project = core.Query(EngineJson.Bytes(request));
            await File.WriteAllBytesAsync(Path.Combine(folder, "project.aeginext"), project);
            using var input = File.OpenRead(source);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(input));
            VideoJobStore.Save(folder, new JsonObject
            {
                ["id"] = id,
                ["kind"] = "video",
                ["title"] = title,
                ["source"] = source,
                ["sha256"] = hash,
                ["video"] = video,
                ["audio"] = audio,
                ["options"] = options.DeepClone(),
                ["state"] = "queued",
                ["progress"] = 0d,
                ["started"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
            ExportService.Start(activity, id);
        }
        catch
        {
            Directory.Delete(folder, true);
            throw;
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
                ExportService.Cancel(id);
            }
            else if (!ExportService.IsActive(id))
            {
                if (action == "taskDelete")
                {
                    Directory.Delete(folder, true);
                }
                else
                {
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
