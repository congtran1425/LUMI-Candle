using LUMI_Candle.Models;
using LUMI_Candle.Models.Database;
using SkiaSharp;

namespace LUMI_Candle.Services;

public sealed class ProductImageStore(string directory, string? bundledDirectory = null)
{
    public const int MaxBytes = 5 * 1024 * 1024;
    private const int MaxSide = 1600;
    private const string UploadPrefix = "/media/products/";
    private const string Defaults = "/images/products/defaults/";
    private const string Legacy = "/images/lumi/";
    private volatile Dictionary<string, string> bundled = BundledFiles(bundledDirectory);

    // Only direct children of the product asset folder can be picked from wwwroot.
    private static Dictionary<string, string> BundledFiles(string? folder)
    {
        if (folder is null)
            return CustomerCatalog.Products.Select(product => $"{product.Sku}.png").ToDictionary(Uri.EscapeDataString);
        if (!Directory.Exists(folder)) return [];
        return new DirectoryInfo(folder).EnumerateFiles()
            .Where(file => !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                file.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
            .Select(file => file.Name)
            .ToDictionary(Uri.EscapeDataString, StringComparer.Ordinal);
    }

    public IEnumerable<(string Path, string Name, Guid? UploadId)> ListImages()
    {
        bundled = BundledFiles(bundledDirectory);
        foreach (var (file, name) in bundled.OrderBy(entry => entry.Value, StringComparer.Ordinal))
            yield return (Defaults + file, name, null);

        if (!Directory.Exists(directory)) yield break;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.webp").OrderByDescending(x => x.LastWriteTimeUtc))
        {
            var path = UploadPrefix + file.Name;
            if (TryUpload(path, out var key) && IsRegularFile(file.FullName))
                yield return (path, file.Name, key);
        }
    }

    // Files copied to the product folder after publish are absent from the static asset manifest.
    public IResult OpenBundled(string fileName)
    {
        if (bundledDirectory is null || !bundled.TryGetValue(Uri.EscapeDataString(fileName), out var name))
            return Results.NotFound();
        var path = Path.Combine(bundledDirectory, name);
        if (!IsRegularFile(path)) return Results.NotFound();
        var contentType = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };
        return Results.File(path, contentType);
    }

    private static bool IsRegularFile(string path) =>
        File.Exists(path) && !new FileInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

    public string? Resolve(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (TryUpload(path, out var key))
            return IsRegularFile(FilePath(key)) ? path : null;

        // The previous seed URLs may still be present while the database is being upgraded.
        var filename = path.StartsWith(Defaults, StringComparison.Ordinal) ? path[Defaults.Length..]
            : path.StartsWith(Legacy, StringComparison.Ordinal) ? path[Legacy.Length..] : null;
        return filename is not null && bundled.TryGetValue(filename, out var name)
            && (bundledDirectory is null || IsRegularFile(Path.Combine(bundledDirectory, name)))
            ? Defaults + filename : null;
    }

    // The catalog stored by ExpandCandleCatalog stays valid without a data migration.
    // Only untouched seed rows get the studio preview. An explicit choice of the original
    // file in Admin must survive a later read just like any uploaded photo.
    public string? ResolveVariant(string sku, ProductVariant variant) =>
        ResolveVariant(sku, variant.Name, variant.ImagePath, variant.UpdatedAt);

    public string? ResolveVariant(string sku, string name, string? path, DateTime? updatedAt)
    {
        if (updatedAt is not null || path is null) return Resolve(path);
        var (original, studio) = (sku, name) switch
        {
            ("CANDLE-LAV-001", "150g - Bấc cotton") => ("-150g-cotton.webp", "150g-cotton"),
            ("CANDLE-LAV-001", "150g - Bấc gỗ") => ("-150g-wood.webp", "150g-wood"),
            ("CANDLE-VAN-002", "150g - Hũ trắng sữa") => (".png", "150g-milk"),
            ("CANDLE-VAN-002", "250g - Hũ trắng sữa") => ("-250g.webp", "250g-milk"),
            ("CANDLE-COF-005", "150g - Hũ thủy tinh nâu") => (".png", "150g"),
            ("CANDLE-COF-005", "250g - Hũ thủy tinh nâu") => ("-250g.webp", "250g"),
            ("CANDLE-SAN-006", "200g - Bấc gỗ") => (".png", "200g-wood"),
            ("CANDLE-SAN-006", "300g - Bấc gỗ") => ("-300g.webp", "300g-wood"),
            ("CANDLE-BLD-007", "160g - Hũ mờ pastel") => (".png", "160g"),
            ("CANDLE-BLD-007", "260g - Hũ mờ pastel") => ("-260g.webp", "260g"),
            ("CANDLE-BLD-008", "100g - Hũ thiếc du lịch") => (".png", "100g-tin"),
            ("CANDLE-BLD-008", "200g - Hũ thủy tinh") => ("-200g.webp", "200g-glass"),
            ("CANDLE-BLD-009", "220g - Hũ Terrazzo") => (".png", "220g-terrazzo"),
            ("CANDLE-BLD-009", "320g - Hũ Terrazzo") => ("-320g.webp", "320g-terrazzo"),
            _ => (null, null)
        };
        if (studio is not null && path == Defaults + sku + original)
            return Resolve($"{Defaults}{sku}-{studio}-studio.webp") ?? Resolve(path);
        return Resolve(path);
    }

    public string? ResolveCover(Product product)
    {
        var cover = product.Variants.FirstOrDefault(v => v.IsCover && v.ImagePath == product.ImagePath);
        return cover is null ? Resolve(product.ImagePath) : ResolveVariant(product.SKU, cover);
    }

    public IResult Open(Guid key)
    {
        if (!IsRegularFile(FilePath(key))) return Results.NotFound();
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
        cancellationToken.ThrowIfCancellationRequested();
        using var bitmap = Decode(file, out var origin);
        cancellationToken.ThrowIfCancellationRequested();
        using var encoded = Encode(bitmap, origin);
        var key = Guid.NewGuid();
        var url = UploadUrl(key);
        Directory.CreateDirectory(directory);
        var tempPath = FilePath(key) + ".tmp";
        var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        try
        {
            await using (output)
                await output.WriteAsync(encoded.ToArray(), cancellationToken);
            File.Move(tempPath, FilePath(key));
        }
        catch
        {
            File.Delete(tempPath);
            throw;
        }
        return url;
    }

    internal static SKBitmap Decode(IFormFile file, out SKEncodedOrigin origin)
    {
        if (file.Length is <= 0 or > MaxBytes)
            throw new ArgumentException("Hãy chọn ảnh có dung lượng tối đa 5 MB và không để tệp trống.");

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

        var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            throw new ArgumentException("Không đọc được nội dung ảnh. Vui lòng chọn tệp khác.");
        }

        origin = codec.EncodedOrigin;
        return bitmap;
    }

    // Apply camera orientation before re-encoding pixels without the original file metadata.
    internal static SKData Encode(SKBitmap source, SKEncodedOrigin origin)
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

    public static string UploadUrl(Guid key) => $"{UploadPrefix}{key:N}.webp";

    public void Delete(Guid key)
    {
        if (!IsRegularFile(FilePath(key))) throw new KeyNotFoundException("Không tìm thấy ảnh đã tải lên.");
        File.Delete(FilePath(key));
    }

    private string FilePath(Guid key) => Path.Combine(directory, $"{key:N}.webp");

    internal static bool TryUpload(string? path, out Guid key)
    {
        key = default;
        return path is not null && path.Length == UploadPrefix.Length + 32 + 5
            && path.StartsWith(UploadPrefix, StringComparison.Ordinal)
            && path.EndsWith(".webp", StringComparison.Ordinal)
            && Guid.TryParseExact(path.AsSpan(UploadPrefix.Length, 32), "N", out key)
            && path == UploadUrl(key);
    }
}
