using Android.Media;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class AudioAnalysis
{
    internal const int SAMPLE_RATE = 16_000;
    internal const int GRAPH_SAMPLE_RATE = 48_000;

    internal static long Decode(string source, int track, string output, Action<double> progress, CancellationToken token, int outputRate = SAMPLE_RATE)
    {
        using var extractor = new MediaExtractor();
        extractor.SetDataSource(source);
        extractor.SelectTrack(track);
        using var format = extractor.GetTrackFormat(track);
        var mime = format.GetString(MediaFormat.KeyMime) ?? throw new InvalidDataException("音轨缺少格式。");
        var rate = format.GetInteger(MediaFormat.KeySampleRate);
        var channels = format.GetInteger(MediaFormat.KeyChannelCount);
        var duration = format.ContainsKey("durationUs") ? format.GetLong("durationUs") : 0;
        var encoding = 2;
        using var codec = MediaCodec.CreateDecoderByType(mime)!;
        codec.Configure(format, null, null, 0);
        codec.Start();
        using var info = new MediaCodec.BufferInfo();
        using var stream = File.Create(output);
        using var writer = new BinaryWriter(stream);
        var inputDone = false;
        var bytes = Array.Empty<byte>();
        long written = 0;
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
                    using var buffer = codec.GetOutputBuffer(index)!;
                    buffer.Position(info.Offset);
                    buffer.Limit(info.Offset + info.Size);
                    if (bytes.Length < info.Size)
                    {
                        bytes = new byte[info.Size];
                    }
                    buffer.Get(bytes, 0, info.Size);
                    var stride = encoding switch { 3 => 1, 4 or 22 => 4, 21 => 3, _ => 2 };
                    var frames = info.Size / (stride * channels);
                    var start = info.PresentationTimeUs * (outputRate / 1_000_000.0);
                    var first = Math.Max(written, (long)Math.Round(start));
                    var end = (long)Math.Round(start + frames * (double)outputRate / rate);
                    stream.Position = first * sizeof(float);
                    for (var sample = first; sample < end; sample++)
                    {
                        var position = Math.Clamp((sample - start) * rate / outputRate, 0, frames - 1);
                        var left = (int)position;
                        var right = Math.Min(left + 1, frames - 1);
                        var mix = 0.0;
                        for (var channel = 0; channel < channels; channel++)
                        {
                            var a = Read(bytes.AsSpan((left * channels + channel) * stride), encoding);
                            var b = Read(bytes.AsSpan((right * channels + channel) * stride), encoding);
                            mix += a + (b - a) * (position - left);
                        }
                        writer.Write((float)(mix / channels));
                    }
                    written = Math.Max(end, written);
                    if (duration > 0)
                    {
                        progress(Math.Clamp((double)info.PresentationTimeUs / duration, 0, 1));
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
        codec.Stop();
        if (written <= 0)
        {
            throw new InvalidDataException("所选音轨没有可用的采样。");
        }
        return written;
    }

    private static float Read(ReadOnlySpan<byte> bytes, int encoding)
    {
        return encoding switch
        {
            3 => (bytes[0] - 128) / 128f,
            4 => BinaryPrimitives.ReadSingleLittleEndian(bytes),
            21 => ((bytes[0] << 8 | bytes[1] << 16 | bytes[2] << 24) >> 8) / 8388608f,
            22 => BinaryPrimitives.ReadInt32LittleEndian(bytes) / 2147483648f,
            _ => BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32768f
        };
    }

    internal static JsonObject Graph(string? pcm, double start, double end, int width, JsonNode? recipe,
        CancellationToken token, bool includeEnergyBoundaries = false)
    {
        var peaks = new JsonArray();
        var spectrum = new JsonArray();
        var graph = new JsonObject { ["peaks"] = peaks, ["spectrum"] = spectrum };
        if (!File.Exists(pcm) || !double.IsFinite(start) || !double.IsFinite(end) || end <= start || token.IsCancellationRequested)
        {
            return graph;
        }
        using var stream = File.OpenRead(pcm);
        var columns = Math.Clamp(width, 1, 1024);
        var rate = Supported(recipe, "SpectrumSampleRate", 16000, [8000, 16000, 24000, 48000]);
        var fftSize = Supported(recipe, "FftSize", 1024, [512, 1024, 2048, 4096]);
        var hop = fftSize / Supported(recipe, "HopDivisor", 4, [2, 4, 8]);
        var bins = Supported(recipe, "FrequencyBins", 128, [64, 128, 256, 512]);
        var bucket = Supported(recipe, "WaveformBaseSamples", 512, [128, 256, 512, 1024, 2048]);
        var window = Supported(recipe, "Window", 0, [0, 1, 2]);
        var lowerHz = Math.Clamp(recipe.Number("MinimumFrequency", 40), 10, rate / 2.0 - 1);
        var upperHz = Math.Clamp(recipe.Number("MaximumFrequency", 8000), lowerHz + 1, rate / 2.0);
        var minDb = Math.Clamp(recipe.Number("MinimumDecibels", -80), -160, -10);
        var maxDb = Math.Clamp(recipe.Number("MaximumDecibels", 0), Math.Max(-40, minDb + 10), Math.Min(20, minDb + 160));
        var firstSample = start * GRAPH_SAMPLE_RATE;
        var samplesPerPixel = (end - start) * GRAPH_SAMPLE_RATE / columns;
        var frameCount = stream.Length / sizeof(float);
        var energy = new byte[columns * bins];
        if (firstSample < frameCount && end > 0)
        {
            var decimation = GRAPH_SAMPLE_RATE / rate;
            var firstFrame = Math.Max(0, (long)Math.Floor(firstSample / (hop * decimation)));
            var lastFrame = (long)Math.Ceiling(Math.Min(end * GRAPH_SAMPLE_RATE, frameCount) / (hop * decimation));
            var filter = DecimationFilter(rate);
            var weights = new double[fftSize];
            for (var i = 0; i < weights.Length; i++)
            {
                var phase = 2 * Math.PI * i / (fftSize - 1);
                weights[i] = window switch
                {
                    1 => 0.54 - 0.46 * Math.Cos(phase),
                    2 => 0.42 - 0.5 * Math.Cos(phase) + 0.08 * Math.Cos(2 * phase),
                    _ => 0.5 - 0.5 * Math.Cos(phase)
                };
            }
            var rows = new int[fftSize / 2 + 1];
            var logarithmicSpan = Math.Log(upperHz / lowerHz);
            for (var i = 1; i < rows.Length; i++)
            {
                var hz = (double)i * rate / fftSize;
                rows[i] = hz > upperHz ? -1 : Math.Min(bins - 1, (int)(Math.Log(Math.Max(hz, lowerHz) / lowerHz) / logarithmicSpan * bins));
            }
            const int FRAMES_PER_BLOCK = 16;
            var filtered = new float[fftSize + (FRAMES_PER_BLOCK - 1) * hop];
            var raw = new float[(filtered.Length - 1) * decimation + filter.Length];
            var fft = new Complex[fftSize];
            var powers = new double[bins];
            var levels = new byte[bins];
            for (var frame = firstFrame; frame < lastFrame; frame += FRAMES_PER_BLOCK)
            {
                if (token.IsCancellationRequested)
                {
                    return new JsonObject();
                }
                var frames = (int)Math.Min(FRAMES_PER_BLOCK, lastFrame - frame);
                var count = fftSize + (frames - 1) * hop;
                var readStart = (frame * hop - fftSize / 2) * decimation - filter.Length / 2;
                ReadPcm(stream, frameCount, readStart, raw.AsSpan(0, (count - 1) * decimation + filter.Length));
                for (var i = 0; i < count; i++)
                {
                    filtered[i] = FilterSample(raw, i * decimation, filter);
                }
                for (var j = 0; j < frames; j++)
                {
                    for (var i = 0; i < fftSize; i++)
                    {
                        fft[i] = filtered[j * hop + i] * weights[i];
                    }
                    Transform(fft);
                    Array.Clear(powers);
                    for (var i = 1; i < rows.Length; i++)
                    {
                        if (rows[i] >= 0)
                        {
                            var value = fft[i];
                            var power = (value.Real * value.Real + value.Imaginary * value.Imaginary) / (fftSize * fftSize);
                            powers[rows[i]] = Math.Max(powers[rows[i]], power);
                        }
                    }
                    for (var band = 0; band < bins; band++)
                    {
                        var db = 10 * Math.Log10(Math.Max(powers[band], 1e-20));
                        levels[band] = (byte)Math.Clamp((db - minDb) * 255 / (maxDb - minDb), 0, 255);
                    }
                    var left = (frame + j) * hop * decimation;
                    var right = Math.Min(frameCount, left + hop * decimation);
                    var first = (int)Math.Clamp(Math.Floor((left - firstSample) / samplesPerPixel), 0, columns);
                    var last = (int)Math.Clamp(Math.Ceiling((right - firstSample) / samplesPerPixel), 0, columns);
                    for (var column = first; column < last; column++)
                    {
                        var offset = column * bins;
                        for (var band = 0; band < bins; band++)
                        {
                            energy[offset + band] = Math.Max(energy[offset + band], levels[band]);
                        }
                    }
                }
            }
        }

        var waveBlock = new float[8192];
        var stride = samplesPerPixel < bucket ? 1L : (long)(bucket * Math.Pow(2, Math.Floor(Math.Log2(samplesPerPixel / bucket))));
        for (var x = 0; x < columns; x++)
        {
            var left = firstSample + samplesPerPixel * x;
            var right = firstSample + samplesPerPixel * (x + 1);
            var minimum = float.PositiveInfinity;
            var maximum = float.NegativeInfinity;
            if (right > 0 && left < frameCount)
            {
                var first = (long)Math.Clamp(Math.Floor(left / stride) * stride, 0, frameCount);
                var last = (long)Math.Clamp(Math.Ceiling(right / stride) * stride, 0, frameCount);
                for (var sample = first; sample < last; sample += waveBlock.Length)
                {
                    if (token.IsCancellationRequested)
                    {
                        return new JsonObject();
                    }
                    var block = waveBlock.AsSpan(0, (int)Math.Min(waveBlock.Length, last - sample));
                    ReadPcm(stream, frameCount, sample, block);
                    foreach (var value in block)
                    {
                        minimum = Math.Min(minimum, value);
                        maximum = Math.Max(maximum, value);
                    }
                }
            }
            peaks.Add(new JsonObject { ["min"] = float.IsFinite(minimum) ? minimum : 0, ["max"] = float.IsFinite(maximum) ? maximum : 0 });
            var bands = new JsonArray();
            for (var band = 0; band < bins; band++)
            {
                bands.Add(energy[x * bins + band] / 255d);
            }
            spectrum.Add(bands);
        }
        if (includeEnergyBoundaries)
        {
            var mayReduce = (double)frameCount / bucket * (2 * sizeof(float));
            const int BUDGET = 8 * 1024 * 1024;
            var reduction = mayReduce > BUDGET ? (long)Math.Pow(2, Math.Ceiling(Math.Log2(mayReduce / BUDGET))) : 1L;
            var strideSamples = bucket * reduction;
            graph["energySampleStride"] = strideSamples;
            graph["energyBoundarySamples"] = EnergyBoundarySamples(stream, frameCount, start, end, strideSamples, token);
        }
        return graph;
    }

    private static JsonArray EnergyBoundarySamples(FileStream stream, long frameCount, double start, double end,
        long stride, CancellationToken token)
    {
        const float THRESHOLD = .035f;
        const double PADDING_SECONDS = .25;
        var samples = new JsonArray();
        var count = (frameCount + stride - 1) / stride;
        if (count < 2)
        {
            return samples;
        }
        var first = (long)Math.Clamp(Math.Ceiling((start - PADDING_SECONDS) * GRAPH_SAMPLE_RATE / stride), 1, count + 1);
        var last = (long)Math.Clamp(Math.Floor((end + PADDING_SECONDS) * GRAPH_SAMPLE_RATE / stride), 0, count - 1);
        if (first > last)
        {
            return samples;
        }
        var buffer = new float[(int)Math.Min(8192, stride)];
        var previous = Amplitude(first - 1);
        for (var index = first; index <= last; index++)
        {
            var current = Amplitude(index);
            if ((previous < THRESHOLD) != (current < THRESHOLD) && Math.Abs(previous - current) >= THRESHOLD / 2)
            {
                samples.Add(index * stride);
            }
            previous = current;
        }
        return samples;

        float Amplitude(long index)
        {
            var startSample = index * stride;
            var endSample = Math.Min(frameCount, startSample + stride);
            var maximum = 0f;
            for (var sample = startSample; sample < endSample; sample += buffer.Length)
            {
                token.ThrowIfCancellationRequested();
                var block = buffer.AsSpan(0, (int)Math.Min(buffer.Length, endSample - sample));
                ReadPcm(stream, frameCount, sample, block);
                foreach (var value in block)
                {
                    maximum = Math.Max(maximum, Math.Abs(value));
                }
            }
            return maximum;
        }
    }

    private static int Supported(JsonNode? recipe, string key, int fallback, ReadOnlySpan<int> valid)
    {
        var value = (int)recipe.Number(key, fallback);
        return valid.Contains(value) ? value : fallback;
    }

    private static void ReadPcm(FileStream stream, long frames, long first, Span<float> samples)
    {
        var start = Math.Clamp(first, 0, frames);
        var end = Math.Clamp(first + samples.Length, 0, frames);
        if (end <= start)
        {
            samples.Clear();
            return;
        }
        var skip = (int)(start - first);
        samples[..skip].Clear();
        var data = samples.Slice(skip, (int)(end - start));
        stream.Position = start * sizeof(float);
        stream.ReadExactly(MemoryMarshal.AsBytes(data));
        for (var i = 0; i < data.Length; i++)
        {
            if (!float.IsFinite(data[i]))
            {
                data[i] = 0;
            }
        }
        samples[(skip + data.Length)..].Clear();
    }

    private static float[] DecimationFilter(int spectrumRate)
    {
        var result = new float[63];
        var cutoff = 0.875 * spectrumRate / (2 * GRAPH_SAMPLE_RATE);
        for (var i = 0; i < result.Length; i++)
        {
            var distance = i - result.Length / 2;
            var sinc = distance == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * distance) / (Math.PI * distance);
            result[i] = (float)(sinc * (0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (result.Length - 1))));
        }
        var sum = result.Sum();
        for (var i = 0; i < result.Length; i++)
        {
            result[i] /= sum;
        }
        return result;
    }

    private static float FilterSample(float[] samples, int offset, float[] filter)
    {
        var i = 0;
        var sum = 0f;
        if (Vector.IsHardwareAccelerated)
        {
            var vector = Vector<float>.Zero;
            for (; i + Vector<float>.Count <= filter.Length; i += Vector<float>.Count)
            {
                vector += new Vector<float>(samples, offset + i) * new Vector<float>(filter, i);
            }
            sum = Vector.Sum(vector);
        }
        for (; i < filter.Length; i++)
        {
            sum += samples[offset + i] * filter[i];
        }
        return sum;
    }

    private static void Transform(Complex[] data)
    {
        for (int i = 1, j = 0; i < data.Length; i++)
        {
            var bit = data.Length >> 1;
            while ((j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }
            j ^= bit;
            if (i < j)
            {
                (data[i], data[j]) = (data[j], data[i]);
            }
        }
        for (var size = 2; size <= data.Length; size *= 2)
        {
            var step = Complex.FromPolarCoordinates(1, -2 * Math.PI / size);
            for (var start = 0; start < data.Length; start += size)
            {
                var factor = Complex.One;
                for (var i = 0; i < size / 2; i++)
                {
                    var even = data[start + i];
                    var odd = factor * data[start + i + size / 2];
                    data[start + i] = even + odd;
                    data[start + i + size / 2] = even - odd;
                    factor *= step;
                }
            }
        }
    }
}
