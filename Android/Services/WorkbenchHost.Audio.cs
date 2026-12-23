using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private AudioPcmSession? audioPcm;
    private AudioAnalysisRecipe? audioRecipe;
    private CancellationTokenSource? audioWork;
    private JsonObject? currentAudioTask;

    public AudioAnalysisSnapshot? AudioSnapshot { get; private set; }
    public event Action? AudioAnalysisChanged;

    private void ResetAudioAnalysis()
    {
        CancelAudioWork();
        if (audioPcm is { } previous)
        {
            previous.Dispose();
            foreach (var task in analysisTasks.OfType<JsonObject>().Where(task => task.Text("resource") == previous.Id))
            {
                task["retryable"] = false;
            }
        }
        audioPcm = null;
        audioRecipe = null;
        PublishAudio(null);
    }

    private void CancelAudioWork()
    {
        if (audioWork is not null && currentAudioTask is { } task && task.Text("state") == "running")
        {
            task["state"] = "cancelling";
        }
        audioWork?.Cancel();
        audioWork = null;
        currentAudioTask = null;
    }

    private void PublishAudio(AudioAnalysisSnapshot? snapshot)
    {
        AudioSnapshot = snapshot;
        if (!disposed)
        {
            AudioAnalysisChanged?.Invoke();
        }
    }

    private void BeginAudioAnalysis()
    {
        if (disposed || audioPcm is not { } source || mediaFile is null)
        {
            return;
        }
        var recipe = AudioAnalysisRecipe.Read(Settings.At("AudioAnalysis.Recipe"));
        if (audioRecipe != recipe)
        {
            CancelAudioWork();
            audioRecipe = recipe;
            PublishAudio(null);
        }
        var spectrum = Settings.Flag("TimelineSpectrumVisible", false);
        if (audioWork is not null || AudioSnapshot is { } snapshot && (!spectrum || snapshot.Spectrum is not null))
        {
            return;
        }
        var cancellation = new CancellationTokenSource();
        audioWork = cancellation;
        var job = NewAnalysisTask("audio", mediaFile, source);
        currentAudioTask = job;
        Guard(() => AnalyzeAudio(source, recipe, spectrum, cancellation, job));
    }

    private async Task AnalyzeAudio(AudioPcmSession source, AudioAnalysisRecipe recipe, bool spectrum,
        CancellationTokenSource cancellation, JsonObject job)
    {
        var token = cancellation.Token;
        var progress = AnalysisProgress(job);
        var current = AudioSnapshot;
        var hadWaveform = current is not null;
        var completed = false;
        var elapsed = Stopwatch.StartNew();
        try
        {
            Changed?.Invoke();
            if (current is null)
            {
                var waveEnd = spectrum ? .5 : 1;
                var pcm = await source.GetPcmAsync(value => progress.Report(value * waveEnd * .75), token);
                var waveform = await Task.Run(() => AudioWaveform.Build(pcm, source.SampleCount, recipe,
                    value => progress.Report(waveEnd * (.75 + .25 * value)), token), token);
                EnsureCurrent();
                current = new(pcm, source.SampleCount, recipe, waveform);
                PublishAudio(current);
                global::Android.Util.Log.Info("AegiNextPerf", $"wave_summary_ready source={source.Id} elapsed_ms={elapsed.ElapsedMilliseconds} bucket={waveform.BucketSamples}");
            }
            if (spectrum && current.Spectrum is null)
            {
                var initial = hadWaveform ? 0 : .5;
                var spectrumElapsed = Stopwatch.StartNew();
                var levels = await Task.Run(() => AudioSpectrum.Build(current.Pcm, 0, source.SampleCount, recipe, false,
                    value => progress.Report(initial + (1 - initial) * value), token), token);
                EnsureCurrent();
                PublishAudio(current with { Spectrum = levels });
                global::Android.Util.Log.Info("AegiNextPerf", $"spectrum_ready source={source.Id} elapsed_ms={spectrumElapsed.ElapsedMilliseconds} column_samples={levels.ColumnSamples}");
            }
            EnsureCurrent();
            job["state"] = "completed";
            job["progress"] = 1;
            completed = true;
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
            var currentTask = ReferenceEquals(cancellation, audioWork);
            if (currentTask)
            {
                audioWork = null;
            }
            cancellation.Dispose();
            if (!disposed)
            {
                Changed?.Invoke();
                if (currentTask && completed && Settings.Flag("TimelineSpectrumVisible", false) && AudioSnapshot?.Spectrum is null)
                {
                    BeginAudioAnalysis();
                }
            }
        }

        void EnsureCurrent()
        {
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(source, audioPcm) || !ReferenceEquals(cancellation, audioWork))
            {
                throw new OperationCanceledException();
            }
        }
    }

    private JsonObject NewAnalysisTask(string kind, string path, AudioPcmSession source)
    {
        var job = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("N"), ["kind"] = kind, ["title"] = Path.GetFileName(path),
            ["resource"] = source.Id, ["state"] = "running", ["progress"] = 0d, ["retryable"] = true,
            ["started"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        if (kind != "audio")
        {
            SpeechReview.Bind(state);
            job["speechRevision"] = SpeechReview.Revision;
        }
        analysisTasks.Insert(0, job);
        return job;
    }

    private IProgress<double> AnalysisProgress(JsonObject job)
    {
        var last = -1d;
        return new Progress<double>(value =>
        {
            if (!disposed && job.Text("state") == "running" && value - last >= .01)
            {
                last = value;
                job["progress"] = value;
                TasksChanged?.Invoke();
            }
        });
    }
}
