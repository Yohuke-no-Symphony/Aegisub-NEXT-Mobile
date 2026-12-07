using Android.Graphics;
using Android.Views;
using Android.Widget;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SubtitleStyleDraftPreview : IDisposable
{
    private const int FRAME_WIDTH = 640;
    private const int FRAME_HEIGHT = 360;
    private const int DEBOUNCE_MILLISECONDS = 100;

    private readonly WorkbenchUi ui;
    private readonly LinearLayout viewport;
    private readonly string directory;
    private readonly string? presetId;
    private readonly ImageView image;
    private readonly TextView status;
    private readonly MobileEngineSession session = new();
    private readonly Lock renderGate = new();
    private CancellationTokenSource? pending;
    private Bitmap? visibleFrame;
    private bool disposed;

    internal SubtitleStyleDraftPreview(WorkbenchUi ui, LinearLayout viewport, string directory, string? presetId)
    {
        this.ui = ui;
        this.viewport = viewport;
        this.directory = directory;
        this.presetId = presetId;
        image = new ImageView(ui.Activity)
        {
            Id = Resource.Id.library_style_preview,
            ContentDescription = ui.L("样式预览"),
            ImportantForAccessibility = ImportantForAccessibility.Yes,
            Background = ui.Background(WorkbenchDesign.Color("subtitlePreviewCanvas", ui.Dark), WorkbenchDesign.Metric("libraryRadius")),
            ClipToOutline = true
        };
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        viewport.AddView(image, new LinearLayout.LayoutParams(0, 0)
        {
            Gravity = GravityFlags.CenterHorizontal,
            BottomMargin = ui.Unit(WorkbenchDesign.Metric("librarySpacing"))
        });
        status = ui.Label("");
        status.Visibility = ViewStates.Gone;
        viewport.AddView(status, -1, -2);
        viewport.LayoutChange += Resize;
    }

    internal void Update(JsonObject? patch)
    {
        if (disposed)
        {
            return;
        }

        pending?.Cancel();
        status.Visibility = ViewStates.Gone;
        if (patch is null)
        {
            return;
        }

        var request = EngineJson.Bytes(new JsonObject
        {
            ["kind"] = "libraryStylePreview",
            ["directory"] = directory,
            ["presetId"] = presetId,
            ["style"] = patch,
            ["text"] = ui.L("示例字幕"),
            ["previewWidth"] = FRAME_WIDTH,
            ["previewHeight"] = FRAME_HEIGHT
        });
        pending = new();
        _ = RenderAsync(request, pending);
    }

    private void Resize(object? sender, View.LayoutChangeEventArgs args)
    {
        var width = viewport.Width - viewport.PaddingLeft - viewport.PaddingRight;
        var height = viewport.Height - viewport.PaddingTop - viewport.PaddingBottom;
        var widthLimit = ui.Unit(WorkbenchDesign.Metric("stylePreviewMaxWidth"));
        var heightLimit = height * WorkbenchDesign.Metric("stylePreviewHeightFraction");
        var targetWidth = Math.Max(0, Math.Min(Math.Min(width, widthLimit), (int)(heightLimit * FRAME_WIDTH / FRAME_HEIGHT)));
        var targetHeight = (int)Math.Round(targetWidth * (double)FRAME_HEIGHT / FRAME_WIDTH);
        var layout = (LinearLayout.LayoutParams)image.LayoutParameters!;
        if (layout.Width == targetWidth && layout.Height == targetHeight)
        {
            return;
        }

        layout.Width = targetWidth;
        layout.Height = targetHeight;
        image.LayoutParameters = layout;
    }

    private async Task RenderAsync(byte[] request, CancellationTokenSource work)
    {
        Bitmap? frame = null;
        try
        {
            await Task.Delay(DEBOUNCE_MILLISECONDS, work.Token);
            frame = await Task.Run(() => Render(request, work.Token), work.Token);
            if (!disposed && !work.IsCancellationRequested)
            {
                image.SetImageBitmap(frame);
                visibleFrame?.Dispose();
                visibleFrame = frame;
                frame = null;
            }
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!disposed && !work.IsCancellationRequested)
            {
                status.Text = ui.L(error.GetBaseException().Message);
                status.Visibility = ViewStates.Visible;
            }
        }
        finally
        {
            frame?.Dispose();
            if (ReferenceEquals(pending, work))
            {
                pending = null;
            }
            work.Dispose();
        }
    }

    private Bitmap Render(byte[] request, CancellationToken cancellationToken)
    {
        lock (renderGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = Bitmap.CreateBitmap(FRAME_WIDTH, FRAME_HEIGHT, Bitmap.Config.Argb8888!)!;
            try
            {
                session.ReadRenderedPixels(request, OverlayBitmap.CopyPixels, frame);
                return frame;
            }
            catch
            {
                frame.Dispose();
                throw;
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        pending?.Cancel();
        viewport.LayoutChange -= Resize;
        image.SetImageDrawable(null);
        visibleFrame?.Dispose();
        visibleFrame = null;
        _ = Task.Run(session.Dispose);
    }
}
