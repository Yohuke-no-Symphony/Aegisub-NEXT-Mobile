using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal sealed class MobileResourceEdit(string fingerprint, ProjectDocument document, string name,
    Guid? selectedLayer, IAsyncDisposable resources, Func<CancellationToken, Task> publish, Action accept) : IDisposable
{
    internal string Fingerprint { get; } = fingerprint;
    internal ProjectDocument Document { get; } = document;
    internal string Name { get; } = name;
    internal Guid? SelectedLayer { get; } = selectedLayer;

    internal void Publish() => publish(CancellationToken.None).GetAwaiter().GetResult();

    internal void Accept() => accept();

    public void Dispose() => resources.DisposeAsync().AsTask().GetAwaiter().GetResult();
}
