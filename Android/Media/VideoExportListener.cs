using AndroidX.Media3.Transformer;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class VideoExportListener : Java.Lang.Object, Transformer.IListener
{
    internal TaskCompletionSource<ExportResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    public void OnCompleted(Composition? composition, ExportResult? result)
    {
        if (result is null)
        {
            Completion.TrySetException(new IOException("编码器未返回完成结果。"));
            return;
        }
        Completion.TrySetResult(result);
    }

    /// <inheritdoc />
    public void OnError(Composition? composition, ExportResult? result, ExportException? error)
        => Completion.TrySetException(new IOException(error?.Message ?? "视频编码失败。", error));
}
