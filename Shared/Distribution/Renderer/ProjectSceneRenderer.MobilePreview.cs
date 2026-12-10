using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering.Images;
using SkiaSharp;

namespace AegiNext.Rendering.Projects;

public sealed partial class ProjectSceneRenderer
{
    private byte[] mobilePreviewPixels = [];
    private (int Width, int Height) mobilePreviewSize;
    private bool mobileOverlayIsPreview;
    private ImmutableArray<EvaluatedLayer> mobilePreviewLayers = [];
    private ImmutableArray<ImageFrameIdentity?> mobilePreviewFrames = [];

    /// <summary>绘制 203 nit SDR 透明叠层。返回像素仅供下次渲染前读取，空叠层返回空缓冲。</summary>
    public byte[] RenderPreviewOverlay(ProjectDocument document, MediaTime time, int width, int height)
    {
        if (width is <= 0 or > 32768 || height is <= 0 or > 32768 || (long)width * height > 33177600)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The preview surface exceeds the pixel budget.");
        }
        return RenderMobileOverlay(document, time, width, height, preview: true);
    }

    /// <summary>按输出尺寸绘制烧录叠层，保留工程参考白；没有可见图层时返回空缓冲。</summary>
    public byte[] RenderBurnInOverlay(ProjectDocument document, MediaTime time, int width, int height) =>
        RenderMobileOverlay(document, time, width, height, preview: false);

    private byte[] RenderMobileOverlay(ProjectDocument document, MediaTime time, int width, int height, bool preview)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        ArgumentNullException.ThrowIfNull(document);

        Prepare(document);
        var layers = EvaluatePreview(time);
        if (layers.IsEmpty)
        {
            return [];
        }
        var tolerateImageFailure = preview && skipUnavailableImagesInPreview;
        var frames = ImageFrames(document, layers, time, tolerateImageFailure);
        if (mobilePreviewSize == (width, height) && mobileOverlayIsPreview == preview &&
            Equivalent(mobilePreviewLayers, layers) && mobilePreviewFrames.SequenceEqual(frames))
        {
            return mobilePreviewPixels;
        }

        mobilePreviewSize = default;
        using var sceneLease = surfacePool.Rent(new(width, height, (float)document.ReferenceWhiteNits));
        var scene = sceneLease.Surface;
        var scaleX = (float)width / document.Width;
        var scaleY = (float)height / document.Height;
        scene.Canvas.SetMatrix(SKMatrix.CreateScale(scaleX, scaleY));
        var blurScale = Math.Min(scaleX, scaleY);
        foreach (var layer in layers)
        {
            DrawLayer(document, scene.Canvas, layer, time, width, height, blurScale, tolerateImageFailure);
        }

        var length = checked(width * height * 4);
        if (mobilePreviewPixels.Length != length)
        {
            mobilePreviewPixels = new byte[length];
        }
        if (!preview || document.ReferenceWhiteNits.Equals(PREVIEW_REFERENCE_WHITE_NITS))
        {
            scene.CopySrgbBgra(mobilePreviewPixels);
        }
        else
        {
            using var output = surfacePool.Rent(new(width, height, PREVIEW_REFERENCE_WHITE_NITS));
            using var image = scene.Snapshot();
            previewWhiteFilter ??= CreatePreviewWhiteFilter((float)(document.ReferenceWhiteNits / PREVIEW_REFERENCE_WHITE_NITS));
            using var paint = new SKPaint { ColorFilter = previewWhiteFilter };
            output.Surface.Canvas.DrawImage(image, 0, 0, paint);
            output.Surface.CopySrgbBgra(mobilePreviewPixels);
        }
        mobilePreviewLayers = layers;
        mobilePreviewFrames = frames;
        mobileOverlayIsPreview = preview;
        mobilePreviewSize = (width, height);
        return mobilePreviewPixels;
    }

    private void ClearMobilePreview()
    {
        mobilePreviewSize = default;
        mobilePreviewFrames = [];
        mobilePreviewLayers = [];
    }
}
