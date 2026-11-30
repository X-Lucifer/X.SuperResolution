using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using SkiaSharp;

namespace X.SuperResolution.Controls;

/// <summary>
/// Loads a small preview for a realized queue row and releases it when the row is recycled.
/// </summary>
public sealed class TaskThumbnail : Image
{
    public static readonly StyledProperty<string> FilePathProperty =
        AvaloniaProperty.Register<TaskThumbnail, string>(nameof(FilePath));

    private const int PreviewPixels = 64;
    private const long MaxDecodeBytes = 128L * 1024 * 1024;
    private const int MaxPngPasses = 8;
    private static readonly SemaphoreSlim DecodeSlots = new(2);
    private CancellationTokenSource _request;

    public string FilePath
    {
        get => GetValue(FilePathProperty);
        set => SetValue(FilePathProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LoadPreview();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ClearPreview();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FilePathProperty && this.IsAttachedToVisualTree())
        {
            LoadPreview();
        }
    }

    private void ClearPreview()
    {
        _request?.Cancel();
        _request = null;
        var previous = Source as Bitmap;
        Source = null;
        previous?.Dispose();
    }

    private void LoadPreview()
    {
        ClearPreview();
        if (!string.IsNullOrEmpty(FilePath))
        {
            _request = new CancellationTokenSource();
            _ = LoadPreviewAsync(FilePath, _request);
        }
    }

    private async Task LoadPreviewAsync(string path, CancellationTokenSource request)
    {
        try
        {
            await DecodeSlots.WaitAsync(request.Token);
            Bitmap bitmap;
            try
            {
                bitmap = await Task.Run(() => DecodePreview(path, request.Token), request.Token);
            }
            finally
            {
                DecodeSlots.Release();
            }

            if (request.IsCancellationRequested)
            {
                bitmap?.Dispose();
            }
            else
            {
                Source = bitmap;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The row was removed, detached, or reused for another image.
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
            }
            request.Dispose();
        }
    }

    private static Bitmap DecodePreview(string path, CancellationToken token)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var codec = SKCodec.Create(file);
            if (codec == null)
            {
                return null;
            }

            // Retain enough resolution on the short edge for the square, including panoramas.
            var scale = Math.Min(1f, (float)PreviewPixels / Math.Min(codec.Info.Width, codec.Info.Height));
            var size = codec.GetScaledDimensions(scale);
            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var preview = new SKBitmap(PreviewPixels, PreviewPixels, SKColorType.Bgra8888, SKAlphaType.Premul);
            var edge = Math.Min(info.Width, info.Height);
            var crop = SKRectI.Create((info.Width - edge) / 2, (info.Height - edge) / 2, edge, edge);
            if ((long)info.Width * info.Height > MaxDecodeBytes / 4)
            {
                if (codec.EncodedFormat != SKEncodedImageFormat.Png || !DecodePngStrips(codec, info, crop, preview, token))
                {
                    return null;
                }
            }
            else
            {
                using var decoded = SKBitmap.Decode(codec, info);
                using var square = new SKBitmap();
                if (decoded == null || !decoded.ExtractSubset(square, crop) ||
                    !square.ScalePixels(preview, new SKSamplingOptions(SKFilterMode.Linear)))
                {
                    return null;
                }
            }

            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, preview.GetPixels(),
                new PixelSize(PreviewPixels, PreviewPixels), new Vector(96, 96), preview.RowBytes);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            // The input can be deleted, inaccessible or invalid. Keep its queue entry usable.
            return null;
        }
    }

    private static bool DecodePngStrips(SKCodec codec, SKImageInfo info, SKRectI crop, SKBitmap preview,
        CancellationToken token)
    {
        // PNG cannot natively shrink on decode. Its incremental decoder can write a crop directly
        // into a tightly packed buffer, including interlaced images. Bound memory and repeat passes.
        var maxSourceRows = MaxDecodeBytes / 4 / crop.Width;
        var rowsPerPass = (int)Math.Min(PreviewPixels, maxSourceRows * PreviewPixels / crop.Height);
        if (rowsPerPass < PreviewPixels / MaxPngPasses || info.Width > MaxDecodeBytes / 4)
        {
            return false;
        }

        var passes = (PreviewPixels + rowsPerPass - 1) / rowsPerPass;
        rowsPerPass = (PreviewPixels + passes - 1) / passes;
        for (var row = 0; row < PreviewPixels; row += rowsPerPass)
        {
            token.ThrowIfCancellationRequested();
            var end = Math.Min(PreviewPixels, row + rowsPerPass);
            var top = crop.Top + (int)((long)row * crop.Height / PreviewPixels);
            var bottom = crop.Top + (int)((long)end * crop.Height / PreviewPixels);
            var strip = new SKRectI(crop.Left, top, crop.Right, bottom);
            using var pixels = new SKBitmap(info.WithSize(strip.Width, strip.Height));
            using var target = new SKBitmap();
            if (codec.StartIncrementalDecode(info, pixels.GetPixels(), pixels.RowBytes, new SKCodecOptions(strip)) != SKCodecResult.Success ||
                codec.IncrementalDecode() != SKCodecResult.Success ||
                !preview.ExtractSubset(target, SKRectI.Create(0, row, PreviewPixels, end - row)) ||
                !pixels.ScalePixels(target, new SKSamplingOptions(SKFilterMode.Linear)))
            {
                return false;
            }
        }
        return true;
    }
}
