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
    private ImmutableArray<EvaluatedLayer> mobilePreviewLayers = [];
    private ImmutableArray<ImageFrameIdentity?> mobilePreviewFrames = [];

    /// <summary>绘制 203 nit SDR 透明叠层。返回像素仅供下次渲染前读取，空叠层返回空缓冲。</summary>
    public byte[] RenderPreviewOverlay(ProjectDocument document, MediaTime time, int width, int height)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        ArgumentNullException.ThrowIfNull(document);
        if (width is <= 0 or > 32768 || height is <= 0 or > 32768 || (long)width * height > 33177600)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The preview surface exceeds the pixel budget.");
        }

        Prepare(document);
        var layers = EvaluatePreview(time);
        if (layers.IsEmpty)
        {
            return [];
        }
        var frames = ImageFrames(document, layers, time, skipUnavailableImagesInPreview);
        if (mobilePreviewSize == (width, height) && Equivalent(mobilePreviewLayers, layers) && mobilePreviewFrames.SequenceEqual(frames))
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
            DrawLayer(document, scene.Canvas, layer, time, width, height, blurScale, skipUnavailableImagesInPreview);
        }

        var length = checked(width * height * 4);
        if (mobilePreviewPixels.Length != length)
        {
            mobilePreviewPixels = new byte[length];
        }
        if (document.ReferenceWhiteNits.Equals(PREVIEW_REFERENCE_WHITE_NITS))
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
