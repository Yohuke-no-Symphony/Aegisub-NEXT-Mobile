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

    private readonly Func<IDisposable>? beginScope;

    internal SharedOverlayWorker(Func<IDisposable>? beginScope)
    {
        this.beginScope = beginScope;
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
        using var threadPool = beginScope?.Invoke();
        using var renderer = new SharedOverlayRenderer();
        foreach (var request in requests.GetConsumingEnumerable())
        {
            using var requestPool = beginScope?.Invoke();
            request(renderer);
        }
    }
}
