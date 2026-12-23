using System.Runtime.InteropServices;
using Xunit;

namespace AegiNext.Mobile.AndroidApp;

public sealed class AudioAnalysisTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("aeginext-android-audio-").FullName;

    [Fact]
    public void WaveformPreservesSignedPeaksAndImpulseAcrossPyramid()
    {
        var samples = Enumerable.Repeat(.2f, 4097).ToArray();
        Array.Fill(samples, -.5f, 512, 512);
        samples[^1] = .95f;
        var file = WritePcm(samples);
        var waveform = AudioWaveform.Build(file, samples.Length, new(), _ => { }, default);
        Assert.Equal(new(.2f, .2f), waveform.Peak(0, 512));
        Assert.Equal(new(-.5f, -.5f), waveform.Peak(512, 1024));
        Assert.Equal(new(-.5f, .95f), waveform.Peak(0, samples.Length));
        Assert.Equal(new(.95f, .95f), waveform.Peak(4096, 4097));
        Assert.Equal(AudioPeak.Silence, waveform.Peak(-512, 0));
    }

    [Fact]
    public void LongMediaCompactionUsesPowerOfTwoLevelsAndPreservesFineResolution()
    {
        var samples = AudioPcmFile.WaveSamples(4 * 60 * 60);
        var recipe = new AudioAnalysisRecipe { WaveformBaseSamples = 128, SpectrumSampleRate = 48000, FftSize = 512,
            HopDivisor = 8, FrequencyBins = 512 };
        var bucket = AudioWaveform.BucketFor(samples, recipe.WaveformBaseSamples);
        var columns = AudioWaveform.CeilingDivide(samples, recipe.HopSize * recipe.Decimation);
        var reduction = AudioSpectrum.ReductionFor(columns, recipe.FrequencyBins);
        Assert.True(bucket > recipe.WaveformBaseSamples);
        Assert.True(reduction > 1);
        Assert.True(System.Numerics.BitOperations.IsPow2(bucket));
        Assert.True(System.Numerics.BitOperations.IsPow2(reduction));
        Assert.InRange(AudioWaveform.CeilingDivide(samples, bucket) * 2 * sizeof(float), 1, 8 * 1024 * 1024);
        Assert.InRange(AudioWaveform.CeilingDivide(columns, reduction) * recipe.FrequencyBins, 1, 16 * 1024 * 1024);
        Assert.Equal(recipe.WaveformBaseSamples, AudioWaveform.BucketFor(48000, recipe.WaveformBaseSamples));
        Assert.Equal(1, AudioSpectrum.ReductionFor(10, recipe.FrequencyBins));
    }

    [Fact]
    public void EnergyBoundaryStaysOnBaseGridAndHonorsTolerance()
    {
        var pcm = new float[2048];
        Array.Fill(pcm, -.1f, 512, 512);
        var wave = AudioWaveform.Build(WritePcm(pcm), pcm.Length, new(), _ => { }, default);
        Assert.Equal(512, wave.EnergyBoundary(550, 256));
        Assert.Equal(1024, wave.EnergyBoundary(1100, 256));
        Assert.Null(wave.EnergyBoundary(550, 20));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SpectrumPlacesToneInCorrectLogFrequencyRow(int window)
    {
        const int RATE = AudioPcmFile.GRAPH_SAMPLE_RATE;
        var samples = Enumerable.Range(0, RATE).Select(index => (float)(.75 * Math.Sin(2 * Math.PI * 440 * index / RATE))).ToArray();
        var pcm = WritePcm(samples);
        var recipe = new AudioAnalysisRecipe { Window = window };
        var spectrum = AudioSpectrum.Build(pcm, 0, RATE, recipe, false, _ => { }, default);
        var column = new byte[recipe.FrequencyBins];
        spectrum.CopyColumn(20 * spectrum.FinestColumnSamples, 480, column);
        var strongest = Array.IndexOf(column, column.Max());
        var expected = (int)(Math.Log(440d / 40) / Math.Log(8000d / 40) * column.Length);
        Assert.InRange(Math.Abs(strongest - expected), 0, 2);
        Assert.True(column[strongest] > 190);
        var coarse = new byte[column.Length];
        spectrum.CopyColumn(0, RATE, coarse);
        Assert.True(coarse[strongest] >= column[strongest]);
    }

    [Theory]
    [InlineData(8000, 512, 2, 64)]
    [InlineData(24000, 2048, 4, 256)]
    [InlineData(48000, 4096, 8, 512)]
    public void SpectrumSupportsEverySampleRateAndRecipeRange(int rate, int fft, int hop, int rows)
    {
        var recipe = new AudioAnalysisRecipe { SpectrumSampleRate = rate, FftSize = fft, HopDivisor = hop,
            FrequencyBins = rows, MaximumFrequency = rate / 2d };
        var samples = Enumerable.Range(0, 24000).Select(index => (float)(.75 * Math.Sin(2 * Math.PI * 880 * index / 48000))).ToArray();
        var pcm = WritePcm(samples);
        var spectrum = AudioSpectrum.Build(pcm, 0, samples.Length, recipe, false, _ => { }, default);
        var column = new byte[rows];
        spectrum.CopyColumn(12000, spectrum.ColumnSamples, column);
        var strongest = Array.IndexOf(column, column.Max());
        var expected = (int)(Math.Log(880d / 40) / Math.Log(recipe.MaximumFrequency / 40d) * rows);
        Assert.InRange(Math.Abs(strongest - expected), 0, 5);
        Assert.True(column[strongest] > 190);
    }

    [Fact]
    public void DetailResolvesRawPeaksAndHiddenSpectrumIsNotProjected()
    {
        var samples = new float[48000];
        samples[799] = -.9f;
        samples[800] = .8f;
        var recipe = new AudioAnalysisRecipe();
        var pcm = WritePcm(samples);
        var waveform = AudioWaveform.Build(pcm, samples.Length, recipe, _ => { }, default);
        var snapshot = new AudioAnalysisSnapshot(pcm, samples.Length, recipe, waveform);
        Assert.True(snapshot.NeedsDetail(799, 801, 2, true, false));
        var detail = snapshot.BuildDetail(799, 801, false, default);
        var graph = snapshot.Project(799, 801, 2, true, false, detail, default);
        Assert.Equal(new(-.9f, -.9f), graph.Peaks![0]);
        Assert.Equal(new(.8f, .8f), graph.Peaks[1]);
        Assert.Null(graph.Spectrum);
    }

    [Fact]
    public void PcmWriterPreservesDelayGapsOverlapAndTail()
    {
        using var stream = new MemoryStream();
        var writer = new AudioPcmTimelineWriter(stream, 48000, 12);
        writer.Append([.1f, .2f, .3f], Microseconds(2, 48000), 48000);
        writer.Append([.4f, .5f], Microseconds(6, 48000), 48000);
        writer.Append([.6f, .7f, .8f], Microseconds(7, 48000), 48000);
        writer.Complete();
        Assert.True(writer.HasSamples);
        Assert.Equal(new float[] { 0, 0, .1f, .2f, .3f, 0, .4f, .5f, .7f, .8f, 0, 0 },
            MemoryMarshal.Cast<byte, float>(stream.ToArray()).ToArray());
    }

    [Fact]
    public void ResamplingAcrossDecoderBlocksMatchesContinuousInput()
    {
        const int INPUT = 44100;
        const int OUTPUT = 48000;
        var samples = Enumerable.Range(0, INPUT).Select(index => (float)Math.Sin(index / 50d)).ToArray();
        var whole = Resample(samples.Length);
        var chunks = Resample(1027);
        Assert.Equal(whole, chunks);

        float[] Resample(int stride)
        {
            using var stream = new MemoryStream();
            var writer = new AudioPcmTimelineWriter(stream, OUTPUT, OUTPUT);
            for (var index = 0; index < samples.Length; index += stride)
            {
                writer.Append(samples.AsSpan(index, Math.Min(stride, samples.Length - index)), Microseconds(index, INPUT), INPUT);
            }
            writer.Complete();
            return MemoryMarshal.Cast<byte, float>(stream.ToArray()).ToArray();
        }
    }

    [Fact]
    public void VoiceSelectionUsesSameSampleGridAndFilterContextAsWholeTrack()
    {
        var samples = Enumerable.Range(0, 48000 * 6).Select(index => MathF.Sin(index * .17f)).ToArray();
        var pcm = WritePcm(samples);
        var all = Path.Combine(directory, "all.f32");
        var selection = Path.Combine(directory, "selection.f32");
        const int START = 12_861;
        const int COUNT = 73_903;
        AudioPcmFile.WriteTimingInput(pcm, all, 16000 * 6, _ => { }, default);
        AudioPcmFile.WriteTimingInput(pcm, selection, COUNT, _ => { }, default, START);
        var expected = File.ReadAllBytes(all).AsSpan(START * sizeof(float), COUNT * sizeof(float));
        Assert.True(expected.SequenceEqual(File.ReadAllBytes(selection)));
    }

    [Fact]
    public void TimingResamplingAttenuatesFrequencyAboveNyquist()
    {
        var input = Path.Combine(directory, "source.f32");
        var output = Path.Combine(directory, "timing.f32");
        var samples = Enumerable.Range(0, 48000).Select(index => (float)(.5 * Math.Sin(2 * Math.PI * 1000 * index / 48000) +
            .5 * Math.Sin(2 * Math.PI * 10000 * index / 48000))).ToArray();
        File.WriteAllBytes(input, MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        AudioPcmFile.WriteTimingInput(input, output, 16000, _ => { }, default);
        var converted = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(output));
        Assert.Equal(16000, converted.Length);
        var errors = 0d;
        for (var index = 100; index < converted.Length - 100; index++)
        {
            var error = converted[index] - .5 * Math.Sin(2 * Math.PI * 1000 * index / 16000);
            errors += error * error;
        }
        Assert.InRange(Math.Sqrt(errors / (converted.Length - 200)), 0, .02);
    }

    [Fact]
    public async Task SharedSourceDecodeSurvivesCancellationOfOneConsumer()
    {
        var source = Path.Combine(directory, "media");
        File.WriteAllText(source, "media");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var calls = 0;
        using var session = new AudioPcmSession(source, 0, .1, directory, (_, _, output, count, progress, token) =>
        {
            Interlocked.Increment(ref calls);
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10), token))
            {
                throw new TimeoutException();
            }
            using var stream = File.Create(output);
            stream.SetLength(count * sizeof(float));
            progress(1);
        }, _ => { });
        using var firstToken = new CancellationTokenSource();
        var first = session.GetPcmAsync(_ => { }, firstToken.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = session.GetPcmAsync(_ => { }, default);
        firstToken.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        release.Set();
        var path = await second.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, calls);
        Assert.Equal(path, await session.GetPcmAsync(_ => { }, default));
        Assert.Equal(1, calls);
        Assert.Equal(session.SampleCount * sizeof(float), new FileInfo(path).Length);
    }

    [Fact]
    public async Task FailedDecodeLeavesNoReusablePartialFileAndCanRetry()
    {
        var source = Path.Combine(directory, "media");
        File.WriteAllText(source, "media");
        var calls = 0;
        using var session = new AudioPcmSession(source, 1, .1, directory, (_, _, output, count, _, _) =>
        {
            using var stream = File.Create(output);
            if (++calls == 1)
            {
                stream.WriteByte(0);
                return;
            }
            stream.SetLength(count * sizeof(float));
        }, _ => { });
        await Assert.ThrowsAsync<InvalidDataException>(() => session.GetPcmAsync(_ => { }, default));
        Assert.Single(Directory.GetFiles(directory));
        var path = await session.GetPcmAsync(_ => { }, default);
        Assert.Equal(2, calls);
        Assert.Equal(session.SampleCount * sizeof(float), new FileInfo(path).Length);
    }

    [Fact]
    public void CancelledSummaryDoesNotPublishResults()
    {
        var source = WritePcm(new float[48000]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => AudioWaveform.Build(source, 48000, new(), _ => { }, cancellation.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => AudioSpectrum.Build(source, 0, 48000, new(), false, _ => { }, cancellation.Token));
    }

    private string WritePcm(float[] samples)
    {
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".f32");
        File.WriteAllBytes(path, MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        return path;
    }

    private static long Microseconds(long sample, int rate) => (long)Math.Round(sample * 1_000_000d / rate);

    public void Dispose() => Directory.Delete(directory, true);
}
