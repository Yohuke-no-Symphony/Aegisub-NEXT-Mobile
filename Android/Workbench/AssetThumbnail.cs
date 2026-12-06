using System.Threading;
using Android.Graphics;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class AssetThumbnail : ImageView
{
    private static readonly SemaphoreSlim decoders = new(2);
    private readonly WorkbenchUi ui;
    private readonly string id;
    private readonly int size;
    private readonly Action<bool>? availabilityChanged;
    private Bitmap? shown;
    private CancellationTokenSource? loading;

    internal AssetThumbnail(WorkbenchUi ui, string id, int size, string label, Action<bool>? availabilityChanged = null) : base(ui.Activity)
    {
        this.ui = ui;
        this.id = id;
        this.size = size;
        this.availabilityChanged = availabilityChanged;
        ContentDescription = label;
        SetScaleType(ScaleType.FitCenter);
        SetPlaceholder(false);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        SetPlaceholder(false);
        loading = new();
        Load(loading.Token);
    }

    protected override void OnDetachedFromWindow()
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = null;
        SetImageDrawable(null);
        shown?.Dispose();
        shown = null;
        base.OnDetachedFromWindow();
    }

    private async void Load(CancellationToken token)
    {
        try
        {
            var path = ui.Host.Query(new()
            {
                ["kind"] = "assetLocalPath",
                ["assetId"] = id
            }).Text("path");
            await decoders.WaitAsync(token);
            Bitmap? result;
            try
            {
                result = await Task.Run(() => Decode(path, size, token), token);
            }
            finally
            {
                decoders.Release();
            }
            if (token.IsCancellationRequested)
            {
                result?.Dispose();
                return;
            }
            if (result is null)
            {
                SetPlaceholder(true);
            }
            else
            {
                shown = result;
                ClearColorFilter();
                SetImageBitmap(result);
            }
            availabilityChanged?.Invoke(result is not null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
            {
                SetPlaceholder(true);
                availabilityChanged?.Invoke(false);
            }
        }
    }

    private void SetPlaceholder(bool unavailable)
    {
        SetImageResource(unavailable ? Resource.Drawable.assets_warning : Resource.Drawable.assets_image);
        SetColorFilter(unavailable ? WorkbenchDesign.Color("warning", ui.Dark) : ui.Secondary);
    }

    private static Bitmap? Decode(string path, int pixels, CancellationToken token)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }
        using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(path, options)?.Dispose();
        if (options.OutWidth <= 0 || options.OutHeight <= 0)
        {
            return null;
        }
        var divisor = 1;
        while (Math.Max(options.OutWidth, options.OutHeight) / (divisor * 2) >= pixels)
        {
            divisor *= 2;
        }
        token.ThrowIfCancellationRequested();
        options.InJustDecodeBounds = false;
        options.InSampleSize = divisor;
        return BitmapFactory.DecodeFile(path, options);
    }
}
