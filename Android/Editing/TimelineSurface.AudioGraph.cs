using Android.Graphics;
using System.Diagnostics;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class TimelineSurface
{
    private Bitmap? audioBitmap;
    private Bitmap? spectrumBitmap;
    private double graphStart;
    private double graphEnd;
    private bool graphDisposed;
    private TimelineAudioGraphRequest? graphRequest;
    private CancellationTokenSource? graphCancellation;
    private AudioAnalysisDetail? audioDetail;
    private AudioAnalysisSnapshot? lastGraphSnapshot;

    private void RefreshGraph()
    {
        if (graphDisposed)
        {
            return;
        }
        var snapshot = Host.AudioSnapshot;
        var wave = IsAudioTrackVisible(AudioTrackKind.WAVEFORM);
        var spectrum = IsAudioTrackVisible(AudioTrackKind.SPECTROGRAM);
        if (snapshot is null || !wave && !spectrum || Width <= Header)
        {
            ClearAudioGraph();
            return;
        }
        if (graphRequest is { } previous && (previous.Snapshot.Pcm != snapshot.Pcm || previous.Snapshot.Recipe != snapshot.Recipe))
        {
            ClearAudioGraph();
        }
        var display = Host.Settings["AudioAnalysis"]?["Display"];
        var request = new TimelineAudioGraphRequest(snapshot, origin, ProjectTime(Width),
            EditingTimestamp.From(Host.State["media"]?["playbackOrigin"]).Seconds, Math.Max(1, Width - (int)Header),
            wave, spectrum, SettingColor("AudioGraph.Waveform", "#79D5DBB0"), SettingColor("AudioGraph.Low", "#161A22"),
            SettingColor("AudioGraph.Mid", "#2F53AC"), SettingColor("AudioGraph.High", "#FFF816"),
            display.Number("WaveformGain", 1), display.Number("SpectrumBrightness", 1), display.Number("SpectrumContrast", 1));
        if (request == graphRequest)
        {
            return;
        }
        graphCancellation?.Cancel();
        graphRequest = request;
        var cancellation = new CancellationTokenSource();
        graphCancellation = cancellation;
        _ = LoadGraph(request, cancellation);
    }

    private async Task LoadGraph(TimelineAudioGraphRequest request, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        var snapshot = request.Snapshot;
        var first = request.FirstSample;
        var end = request.EndSample;
        var width = request.Width;
        try
        {
            var startIndex = (long)Math.Clamp(Math.Floor(first), 0, snapshot.SampleCount);
            var endIndex = (long)Math.Clamp(Math.Ceiling(end), 0, snapshot.SampleCount);
            var needsDetail = endIndex > startIndex && snapshot.NeedsDetail(first, end, width, request.Wave, request.Spectrum);
            var needsSpectrum = needsDetail && snapshot.NeedsSpectrumDetail((end - first) / width, request.Spectrum);
            var detail = needsDetail && audioDetail?.Covers(startIndex, endIndex, needsSpectrum) == true ? audioDetail : null;
            if (!await ProjectAndDisplay(detail))
            {
                return;
            }
            if (!ReferenceEquals(lastGraphSnapshot, snapshot))
            {
                lastGraphSnapshot = snapshot;
                global::Android.Util.Log.Info("AegiNextPerf", $"graph_ready wave={request.Wave} spectrum={request.Spectrum && snapshot.Spectrum is not null} width={width}");
            }
            if (!needsDetail || detail is not null)
            {
                return;
            }
            await Task.Delay(80, token);
            var elapsed = Stopwatch.StartNew();
            detail = await Task.Run(() => snapshot.BuildDetail(startIndex, endIndex, needsSpectrum, token), token);
            if (!IsCurrent())
            {
                return;
            }
            audioDetail = detail;
            if (await ProjectAndDisplay(detail))
            {
                global::Android.Util.Log.Info("AegiNextPerf", $"detail_ready elapsed_ms={elapsed.ElapsedMilliseconds} samples={detail.EndSample - detail.StartSample} spectrum={needsSpectrum}");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // The already displayed summary remains usable if its local PCM detail was evicted.
            global::Android.Util.Log.Warn("AegiNextPerf", $"audio_graph_detail_failed {error.GetType().Name}");
        }
        finally
        {
            if (ReferenceEquals(graphCancellation, cancellation))
            {
                graphCancellation = null;
            }
            cancellation.Dispose();
        }

        bool IsCurrent() => !graphDisposed && !token.IsCancellationRequested && ReferenceEquals(graphCancellation, cancellation);

        async Task<bool> ProjectAndDisplay(AudioAnalysisDetail? detail)
        {
            var (wave, spectrum) = await Task.Run(() =>
            {
                var graph = snapshot.Project(first, end, width, request.Wave, request.Spectrum, detail, token);
                return CreateAudioBitmaps(request, graph, token);
            }, token);
            if (!IsCurrent())
            {
                wave?.Dispose();
                spectrum?.Dispose();
                return false;
            }
            audioBitmap?.Dispose();
            spectrumBitmap?.Dispose();
            audioBitmap = wave;
            spectrumBitmap = spectrum;
            graphStart = request.Start;
            graphEnd = request.End;
            Invalidate();
            return true;
        }
    }

    private static (Bitmap? Wave, Bitmap? Spectrum) CreateAudioBitmaps(TimelineAudioGraphRequest request, AudioGraphData graph,
        CancellationToken token)
    {
        var width = graph.Width;
        Bitmap? wave = null;
        Bitmap? spectrum = null;
        try
        {
            if (graph.Peaks is { } peaks)
            {
                const int HEIGHT = 96;
                var wavePixels = new int[width * HEIGHT];
                var waveColor = request.WaveColor.ToArgb();
                for (var x = 0; x < width; x++)
                {
                    if ((x & 63) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    var top = Math.Clamp((int)((1 - peaks[x].Maximum * request.Gain) * (HEIGHT - 1) / 2), 0, HEIGHT - 1);
                    var bottom = Math.Clamp((int)((1 - peaks[x].Minimum * request.Gain) * (HEIGHT - 1) / 2), top, HEIGHT - 1);
                    for (var y = top; y <= bottom; y++)
                    {
                        wavePixels[y * width + x] = waveColor;
                    }
                }
                wave = Bitmap.CreateBitmap(wavePixels, width, HEIGHT, Bitmap.Config.Argb8888!);
            }
            if (graph.Spectrum is { } levels)
            {
                var rows = graph.FrequencyRows;
                var spectrumPixels = new int[width * rows];
                var palette = new int[256];
                for (var index = 0; index < palette.Length; index++)
                {
                    var fraction = Math.Clamp((index / 255d - .5) * request.Contrast + .5, 0, 1) * request.Brightness;
                    var from = fraction <= .5 ? request.Low : request.Mid;
                    var to = fraction <= .5 ? request.Mid : request.High;
                    var mix = Math.Clamp(fraction <= .5 ? fraction * 2 : (fraction - .5) * 2, 0, 1);
                    int Blend(byte a, byte b) => (int)(a + (b - a) * mix);
                    palette[index] = unchecked((int)0xFF000000) | Blend(from.R, to.R) << 16 |
                                     Blend(from.G, to.G) << 8 | Blend(from.B, to.B);
                }
                for (var y = 0; y < rows; y++)
                {
                    token.ThrowIfCancellationRequested();
                    for (var x = 0; x < width; x++)
                    {
                        spectrumPixels[y * width + x] = palette[levels[x * rows + rows - y - 1]];
                    }
                }
                spectrum = Bitmap.CreateBitmap(spectrumPixels, width, rows, Bitmap.Config.Argb8888!);
            }
            return (wave, spectrum);
        }
        catch
        {
            wave?.Dispose();
            spectrum?.Dispose();
            throw;
        }
    }

    private void ClearAudioGraph()
    {
        graphCancellation?.Cancel();
        graphRequest = null;
        lastGraphSnapshot = null;
        audioDetail = null;
        audioBitmap?.Dispose();
        spectrumBitmap?.Dispose();
        audioBitmap = null;
        spectrumBitmap = null;
        Invalidate();
    }

    private void DisposeAudioGraph()
    {
        graphDisposed = true;
        ClearAudioGraph();
    }
}
