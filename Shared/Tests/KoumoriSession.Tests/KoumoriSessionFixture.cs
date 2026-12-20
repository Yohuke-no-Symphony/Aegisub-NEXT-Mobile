namespace AegiNext.Mobile.KoumoriSession.Tests;

internal sealed class KoumoriSessionFixture : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"koumori-mobile-session-{Guid.NewGuid():N}");

    internal KoumoriSessionFixture()
    {
        ModelDirectory = Path.Combine(directory, "model");
        Directory.CreateDirectory(ModelDirectory);
        var source = Path.Combine(Environment.GetEnvironmentVariable("KOUMORI_GENERATION_SNAP_FIXTURE")!, "package");
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(ModelDirectory, Path.GetFileName(file)));
        }

        PcmPath = Path.Combine(directory, "silence.f32");
        File.WriteAllBytes(PcmPath, new byte[SampleCount * sizeof(float)]);
    }

    internal string ModelDirectory { get; }
    internal string PcmPath { get; }
    internal int SampleCount => 16000;

    public void Dispose() => Directory.Delete(directory, true);
}
