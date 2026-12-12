using LUMI_Candle.Models;
using SkiaSharp;

namespace LUMI_Candle.Services;

public sealed class ProductImageStore(string directory, ILogger<ProductImageStore> logger)
{
    public const int MaxBytes = 5 * 1024 * 1024;
    private const int MaxSide = 1600;
    private const string UploadPrefix = "/media/products/";
    private const string Defaults = "/images/products/defaults/";
    private const string Legacy = "/images/lumi/";
    private static readonly HashSet<string> BundledFiles = CustomerCatalog.Products
        .Select(product => $"{product.Sku}.png").ToHashSet(StringComparer.Ordinal);

    public string? Resolve(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (TryUpload(path, out var key))
            return File.Exists(FilePath(key)) ? path : null;

        // The previous seed URLs may still be present while the database is being upgraded.
        var filename = path.StartsWith(Defaults, StringComparison.Ordinal) ? path[Defaults.Length..]
            : path.StartsWith(Legacy, StringComparison.Ordinal) ? path[Legacy.Length..] : null;
        return filename is not null && BundledFiles.Contains(filename) ? Defaults + filename : null;
    }

    public IResult Open(Guid key)
    {
        try
        {
            var stream = new FileStream(FilePath(key), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            return Results.File(stream, "image/webp");
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Results.NotFound();
        }
    }

    public async Task<string> SaveAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is <= 0 or > MaxBytes)
            throw new ArgumentException("Hãy chọn ảnh có dung lượng tối đa 5 MB và không để tệp trống.");

        cancellationToken.ThrowIfCancellationRequested();
        using var input = file.OpenReadStream();
        using var codec = SKCodec.Create(input);
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (codec is null || (codec.EncodedFormat, extension) is not (
            (SKEncodedImageFormat.Jpeg, ".jpg" or ".jpeg") or
            (SKEncodedImageFormat.Png, ".png") or
            (SKEncodedImageFormat.Webp, ".webp")))
            throw new ArgumentException("Ảnh phải là tệp JPG, PNG hoặc WebP có phần mở rộng phù hợp.");

        var (w, h) = (codec.Info.Width, codec.Info.Height);
        if (w is <= 0 or > 8192 || h is <= 0 or > 8192 || (long)w * h > 16_000_000 || codec.FrameCount > 1)
            throw new ArgumentException("Chọn ảnh tĩnh tối đa 16 triệu điểm ảnh, mỗi cạnh không quá 8192 px.");

        using var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new ArgumentException("Không đọc được nội dung ảnh. Vui lòng chọn tệp khác.");

        cancellationToken.ThrowIfCancellationRequested();
        using var encoded = Encode(bitmap, codec.EncodedOrigin);
        var key = Guid.NewGuid();
        var url = $"{UploadPrefix}{key:N}.webp";
        Directory.CreateDirectory(directory);
        var output = new FileStream(FilePath(key), FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        try
        {
            await using (output)
                await output.WriteAsync(encoded.ToArray(), cancellationToken);
        }
        catch
        {
            DeleteUpload(url);
            throw;
        }
        return url;
    }

    // Apply camera orientation before re-encoding pixels without the original file metadata.
    private static SKData Encode(SKBitmap source, SKEncodedOrigin origin)
    {
        var scale = Math.Min(1f, (float)MaxSide / Math.Max(source.Width, source.Height));
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var transpose = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var size = new SKImageInfo(transpose ? h : w, transpose ? w : h);
        using var surface = SKSurface.Create(size);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(size.Width / 2f, size.Height / 2f);
        if (transpose) canvas.RotateDegrees(90);
        if (origin is SKEncodedOrigin.TopRight or SKEncodedOrigin.BottomRight
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom)
            canvas.Scale(-1, 1);
        if (origin is SKEncodedOrigin.BottomLeft or SKEncodedOrigin.BottomRight
            or SKEncodedOrigin.LeftTop or SKEncodedOrigin.LeftBottom)
            canvas.Scale(1, -1);

        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, SKRect.Create(-w / 2f, -h / 2f, w, h), new SKSamplingOptions(SKFilterMode.Linear));
        using var result = surface.Snapshot();
        return result.Encode(SKEncodedImageFormat.Webp, 90);
    }

    public static bool IsUpload(string? path) => TryUpload(path, out _);

    public void DeleteUpload(string? path)
    {
        if (!TryUpload(path, out var key)) return;
        try
        {
            File.Delete(FilePath(key));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not remove unused product image {Key}", key);
        }
    }

    private string FilePath(Guid key) => Path.Combine(directory, $"{key:N}.webp");

    private static bool TryUpload(string? path, out Guid key)
    {
        key = default;
        return path is not null && path.Length == UploadPrefix.Length + 32 + 5
            && path.StartsWith(UploadPrefix, StringComparison.Ordinal)
            && path.EndsWith(".webp", StringComparison.Ordinal)
            && Guid.TryParseExact(path.AsSpan(UploadPrefix.Length, 32), "N", out key);
    }
}
