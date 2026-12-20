using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace AegiNext.Mobile.AndroidApp;

// A single selected audio stream owns one shared 48 kHz decode, regardless of the consumers requesting it.
internal sealed class AudioPcmSession : IDisposable
{
    private readonly object gate = new();
    private readonly string source;
    private readonly int track;
    private readonly string pcm;
    private readonly long length;
    private readonly DateTime modified;
    private readonly AudioPcmDecoder decodeSource;
    private readonly Action<string> diagnostic;
    private readonly List<Action<double>> listeners = [];
    private CancellationTokenSource? decodeCancellation;
    private Task<string>? decode;
    private double fraction;
    private int decodeCount;
    private bool disposed;

    internal AudioPcmSession(string source, int track, double duration, string cacheDirectory, AudioPcmDecoder decodeSource,
        Action<string> diagnostic)
    {
        this.source = source;
        this.track = track;
        this.decodeSource = decodeSource;
        this.diagnostic = diagnostic;
        Duration = duration;
        SampleCount = AudioPcmFile.WaveSamples(duration);
        var information = new FileInfo(source);
        length = information.Length;
        modified = information.LastWriteTimeUtc;
        var key = $"48k-mono-timeline-v2|{source}|{length}|{modified.Ticks}|{track}|{SampleCount}";
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        pcm = Path.Combine(cacheDirectory, digest + ".48k.f32");
    }

    internal double Duration { get; }
    internal long SampleCount { get; }
    internal string Id { get; } = Guid.NewGuid().ToString("N");

    internal bool Matches(string path, int index, double duration)
    {
        var information = new FileInfo(path);
        return source == path && track == index && Duration == duration && information.Exists &&
               information.Length == length && information.LastWriteTimeUtc == modified;
    }

    internal async Task<string> GetPcmAsync(Action<double> progress, CancellationToken token)
    {
        Task<string> task;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            if (!Matches(source, track, Duration))
            {
                throw new IOException("音频分析期间媒体已改变。");
            }
            if (decode is null || decode.IsFaulted || decode.IsCanceled || decodeCancellation?.IsCancellationRequested == true ||
                decode.IsCompletedSuccessfully && !ValidCache())
            {
                decodeCancellation = new();
                var cancellation = decodeCancellation;
                fraction = 0;
                listeners.Clear();
                decode = Task.Run(() => Prepare(cancellation));
            }
            task = decode;
            progress(fraction);
            listeners.Add(progress);
        }
        try
        {
            return await task.WaitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                if (ReferenceEquals(task, decode))
                {
                    listeners.Remove(progress);
                    if (listeners.Count == 0 && !task.IsCompleted)
                    {
                        decodeCancellation?.Cancel();
                    }
                }
            }
        }
    }

    private string Prepare(CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        var stage = pcm + "." + Guid.NewGuid().ToString("N");
        try
        {
            token.ThrowIfCancellationRequested();
            var elapsed = Stopwatch.StartNew();
            var cacheHit = ValidCache();
            if (!cacheHit)
            {
                Interlocked.Increment(ref decodeCount);
                decodeSource(source, track, stage, SampleCount, value => Report(cancellation, value), token);
                token.ThrowIfCancellationRequested();
                if (new FileInfo(stage).Length != SampleCount * sizeof(float))
                {
                    throw new InvalidDataException("音频分析缓存长度无效。");
                }
                if (!Matches(source, track, Duration))
                {
                    throw new IOException("音频分析期间媒体已改变。");
                }
                File.Move(stage, pcm, true);
            }
            if (!Matches(source, track, Duration))
            {
                throw new IOException("音频分析期间媒体已改变。");
            }
            Report(cancellation, 1);
            diagnostic($"source_decode source={Id} cache_hit={cacheHit} decode_count={decodeCount} samples={SampleCount} elapsed_ms={elapsed.ElapsedMilliseconds}");
            return pcm;
        }
        finally
        {
            try
            {
                File.Delete(stage);
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(cancellation, decodeCancellation))
                    {
                        decodeCancellation = null;
                    }
                    cancellation.Dispose();
                }
            }
        }
    }

    private bool ValidCache() => File.Exists(pcm) && new FileInfo(pcm).Length == SampleCount * sizeof(float);

    private void Report(CancellationTokenSource cancellation, double value)
    {
        lock (gate)
        {
            if (!ReferenceEquals(cancellation, decodeCancellation) || disposed)
            {
                return;
            }
            fraction = Math.Max(fraction, value);
            foreach (var listener in listeners)
            {
                listener(fraction);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            listeners.Clear();
            decodeCancellation?.Cancel();
        }
    }
}
