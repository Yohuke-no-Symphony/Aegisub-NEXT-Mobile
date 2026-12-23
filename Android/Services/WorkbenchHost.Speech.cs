using AegiNext.Mobile.Engine;
using Android.Provider;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private TaskCompletionSource<IReadOnlyList<Uri>>? speechPicker;
    private string? speechPcm;
    private (string Input, MobileKoumoriBackend Backend, string? Path, JsonObject Result)? alignment;
    private Android.Content.ISharedPreferences SpeechSettings =>
        activity.GetSharedPreferences("speech", Android.Content.FileCreationMode.Private)!;

    private string Device(string key) => SpeechSettings.GetString(key, "auto") ?? "auto";

    private MobileKoumoriBackend TimingBackend() => Device("koumori") switch
    {
        "auto" => diagnosticBackend,
        "cpu" => MobileKoumoriBackend.Cpu,
        "qnn" => MobileKoumoriBackend.Qnn,
        _ => throw new NotSupportedException("不支持的计算设备。")
    };

    private MobileKoumoriSession TimingSession(MobileKoumoriBackend backend) =>
        new(AndroidKoumoriRuntime.CreateOptions(activity, diagnostics: koumoriDiagnostics, backend: backend,
            requireFullEncoderOffload: backend == MobileKoumoriBackend.Qnn ||
                System.Environment.GetEnvironmentVariable("AEGINEXT_KOUMORI_STRICT_OFFLOAD") == "1"));

    private async Task<(string Input, JsonObject Result)> TimingPrediction(AudioPcmSession pcm, bool force,
        IProgress<double> progress, CancellationToken token)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var backend = TimingBackend();
        var path = SpeechSettings.GetBoolean("imported", false)
            ? File.ReadAllText(Path.Combine(root, "models", "koumori", "active")) : null;
        if (currentBackend != backend)
        {
            var old = koumori;
            koumori = TimingSession(backend);
            currentBackend = backend;
            await old.DisposeAsync();
            token.ThrowIfCancellationRequested();
        }
        var session = koumori;
        var temp = await SpeechInputAsync(pcm, progress, token);
        if (!force && alignment is { } cached && cached.Input == temp && cached.Backend == backend && cached.Path == path)
        {
            return (temp, cached.Result);
        }
        global::Android.Util.Log.Info("AegiNextPerf", $"koumori_pcm_ready source={pcm.Id} elapsed_ms={elapsed.ElapsedMilliseconds}");
        (string ModelDirectory, string EncoderVariantDirectory) model = path is null
            ? await Task.Run(() => OfflineModel.InstallAsync(activity, token), token)
            : (Path.Combine(root, "models", "koumori", Path.GetFileName(path)), string.Empty);
        global::Android.Util.Log.Info("AegiNextPerf", $"koumori_model_ready source={pcm.Id} elapsed_ms={elapsed.ElapsedMilliseconds}");
        var predicted = await session.AnalyzeAsync(model.ModelDirectory, temp, new FileInfo(temp).Length / sizeof(float),
            new KoumoriTaskProgress(progress, .12, force ? 1 : .5), token, encoderVariantDirectory: model.EncoderVariantDirectory);
        token.ThrowIfCancellationRequested();
        var results = EngineJson.Object(predicted);
        alignment = (temp, backend, path, results);
        return (temp, results);
    }

    private async Task<string> SpeechInputAsync(AudioPcmSession pcm, IProgress<double> progress, CancellationToken token)
    {
        var decoded = await pcm.GetPcmAsync(value => progress.Report(value * .09), token);
        var path = Path.Combine(activity.CacheDir!.AbsolutePath, pcm.Id + ".16k.f32");
        var samples = AudioPcmFile.TimingSamples(pcm.Duration);
        if (speechPcm != path || !File.Exists(path) || new FileInfo(path).Length != samples * sizeof(float))
        {
            var stage = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                await Task.Run(() => AudioPcmFile.WriteTimingInput(decoded, stage, samples,
                    value => progress.Report(.09 + .03 * value), token), token);
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(pcm, audioPcm))
                {
                    throw new OperationCanceledException();
                }
                File.Move(stage, path, true);
                speechPcm = path;
            }
            finally
            {
                File.Delete(stage);
            }
        }
        return path;
    }

    private void ClearSpeechInput()
    {
        if (speechPcm is { } path)
        {
            speechPcm = null;
            File.Delete(path);
        }
    }

    private async Task AnalyzeSpeech(JsonObject options)
    {
        if (disposed || timingWork != null)
        {
            return;
        }
        EnsureSpeechDraftsCommitted?.Invoke();
        if (mediaFile is not { } source || audioPcm is not { } pcm)
        {
            throw new IOException("请先选择含音频的媒体。");
        }
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        timingWork = cancellation;
        var mode = options.Text("mode");
        var job = NewAnalysisTask(mode, source, pcm);
        job["speechOptions"] = options.DeepClone();
        currentTimingTask = job;
        var offset = Origin;
        var device = Device(mode == "speakers" ? "speakers" : "whisper");
        job["requestedBackend"] = device;
        try
        {
            Refresh();
            var progress = AnalysisProgress(job);
            var request = options.DeepClone().AsObject();
            request["action"] = "analyze";
            request["library"] = library;
            request["device"] = device;
            var speech = new MobileSpeech(root);
            request["modelIds"] = EngineJson.Object(speech.SelectedModelIds());
            var align = mode == "speakers" && preferences["Koumori"].Flag("Enabled", true);
            if (align)
            {
                var requested = Device("koumori");
                job["timingDevice"] = requested;
                request["maximumSnapMilliseconds"] = (int)preferences["Koumori"].Number("MaximumSnapMilliseconds", 250);
                try
                {
                    var (path, timing) = await TimingPrediction(pcm, false, progress, token);
                    request["pcm"] = path;
                    request["timing"] = timing["segments"]?.DeepClone();
                    job["timingDevice"] = requested + " → " + timing.Text("backend") +
                        (timing.Text("fallbackReason") is { Length: > 0 } reason ? " · " + reason : "");
                }
                catch (Exception error) when (requested == "auto" && error is not OperationCanceledException &&
                    !token.IsCancellationRequested && error is IOException or InvalidOperationException or NotSupportedException or InvalidDataException)
                {
                    job["timingDevice"] = requested + " · " + error.GetBaseException().Message;
                }
            }
            request["pcm"] ??= await SpeechInputAsync(pcm, progress, token);
            foreach (var range in request.Rows("intervals").Append(request))
            {
                if (range["start"] != null && range["end"] != null)
                {
                    range["start"] = range["start"].Seconds() + offset;
                    range["end"] = range["end"].Seconds() + offset;
                }
            }
            var data = await Task.Run(() => speech.ExecuteAsync(EngineJson.Bytes(request),
                new KoumoriTaskProgress(progress, align ? .5 : .12), token), token);
            var result = EngineJson.Object(data);
            job["backend"] = result["backend"]?.DeepClone();
            job["fallbackReason"] = result["fallbackReason"]?.DeepClone();
            foreach (var row in result.Rows("rows"))
            {
                row["start"] = row["start"].Seconds() - offset;
                row["end"] = row["end"].Seconds() - offset;
            }
            var output = result["rows"]!.AsArray();
            try
            {
                token.ThrowIfCancellationRequested();
                CompleteSpeechReview(job, options, output);
            }
            catch
            {
                SpeechReviewStore.DiscardExcerpts(output.OfType<JsonObject>());
                throw;
            }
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
            job["message"] = error.GetBaseException().Message;
        }
        finally
        {
            if (ReferenceEquals(cancellation, timingWork))
            {
                timingWork = null;
            }
            if (!disposed)
            {
                Refresh();
            }
        }
    }

    public async Task<JsonObject> SpeechModels(JsonObject request, IProgress<double> progress, CancellationToken token)
    {
        DirectoryInfo? stage = null;
        try
        {
            if (request.Text("action") == "import")
            {
                var kind = request.Text("kind");
                if (pendingAction != null || speechPicker != null)
                {
                    throw new InvalidOperationException("文件选择器正在使用中。");
                }
                speechPicker = new(TaskCreationOptions.RunContinuationsAsynchronously);
                IReadOnlyList<Uri> uris;
                try
                {
                    Pick("speechModel", new(), folder: kind == "koumori" || request.Flag("folder"), many: kind == "extraction", persist: false);
                    uris = await speechPicker.Task.WaitAsync(token);
                }
                finally
                {
                    speechPicker = null;
                }
                if (uris.Count == 0)
                {
                    throw new OperationCanceledException();
                }
                stage = Directory.CreateTempSubdirectory("speech-import-");
                var paths = new JsonArray();
                if (kind == "koumori")
                {
                    var tree = uris.Single();
                    var folder = DocumentStore.TreeRoot(tree);
                    var manifest = documents.Child(tree, folder, "manifest.json") ?? throw new InvalidDataException("缺少 manifest.json。");
                    var path = Path.Combine(stage.FullName, "manifest.json");
                    await documents.CopyToStage(manifest, path, token);
                    var data = EngineJson.Object(await File.ReadAllBytesAsync(path, token));
                    foreach (var key in new[] { "modelFile", "frontendFile", "decoderFile", "encoderFile", "encoderFrontendFile", "encoderLicenseFile", "snapModelFile" })
                    {
                        if (data[key]?.GetValue<string>() is not { } name)
                        {
                            continue;
                        }
                        if (name != Path.GetFileName(name) || name is "." or "..")
                        {
                            throw new InvalidDataException("Invalid model file name.");
                        }
                        var item = documents.Child(tree, folder, name) ?? throw new FileNotFoundException(name);
                        await documents.CopyToStage(item, Path.Combine(stage.FullName, name), token);
                    }
                    paths.Add(stage.FullName);
                }
                else if (kind == "whisper" && request.Flag("folder"))
                {
                    var tree = uris.Single();
                    var folder = DocumentStore.TreeRoot(tree);
                    var items = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, DocumentsContract.GetDocumentId(folder))!;
                    using var cursor = activity.ContentResolver!.Query(items,
                        [DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName], null, null, null);
                    while (cursor?.MoveToNext() == true)
                    {
                        token.ThrowIfCancellationRequested();
                        var name = cursor.GetString(1);
                        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name ||
                            !(name == "active-model" || name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }
                        var item = DocumentsContract.BuildDocumentUriUsingTree(tree, cursor.GetString(0))!;
                        await documents.CopyToStage(item, Path.Combine(stage.FullName, name), token);
                    }
                    paths.Add(stage.FullName);
                }
                else
                {
                    foreach (var uri in uris)
                    {
                        var name = Path.GetFileName(documents.Name(uri));
                        if (string.IsNullOrEmpty(name) || name is "." or "..")
                        {
                            throw new InvalidDataException("Invalid model file name.");
                        }
                        var path = Path.Combine(stage.FullName, name);
                        await documents.CopyToStage(uri, path, token);
                        paths.Add(path);
                    }
                }
                request["paths"] = paths;
            }
            var bytes = await Task.Run(() => new MobileSpeech(root).ExecuteAsync(EngineJson.Bytes(request), progress, token), token);
            return EngineJson.Object(bytes);
        }
        finally
        {
            stage?.Delete(true);
        }
    }
}
