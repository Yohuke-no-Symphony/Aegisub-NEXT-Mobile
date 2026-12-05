using System.Collections.Concurrent;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Mobile.Engine;

internal sealed class SharedOverlayWorker : IDisposable
{
    private readonly BlockingCollection<Action<SharedOverlayRenderer>> requests = new(1);
    private readonly Thread renderThread;

    internal SharedOverlayWorker()
    {
        renderThread = new Thread(Run)
        {
            IsBackground = true,
            Name = "AegiNext shared overlay"
        };
        renderThread.Start();
    }

    internal byte[] Render(ProjectDocument document, MediaTime time, string? projectDirectory,
        ImmutableArray<FontFamilyBundle> fonts, Guid fontRevision, (int Width, int Height)? previewSize)
        => Use(renderer => renderer.Render(document, time, projectDirectory, fonts, fontRevision, previewSize));

    internal T Use<T>(Func<SharedOverlayRenderer, T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        requests.Add(renderer =>
        {
            try
            {
                completion.SetResult(action(renderer));
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        });

        return completion.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        requests.CompleteAdding();
        renderThread.Join();
        requests.Dispose();
    }

    private void Run()
    {
        using var threadPool = AppleAutoreleasePool.Begin();
        using var renderer = new SharedOverlayRenderer();
        foreach (var request in requests.GetConsumingEnumerable())
        {
            using var requestPool = AppleAutoreleasePool.Begin();
            request(renderer);
        }
    }
}
