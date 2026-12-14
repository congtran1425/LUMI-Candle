using SkiaSharp;

namespace LUMI_Candle.Services.Blog;

public sealed class BlogMediaStorage(IWebHostEnvironment environment, IConfiguration configuration, TimeProvider clock)
{
    private const string Prefix = "/uploads/blog/";
    public const int MaxBytes = ProductImageStore.MaxBytes;
    private static readonly BlogMedia[] Bundled =
    [
        new("/images/lumi/about/candle.jpg", 0, 0, "Rót sáp nến"),
        new("/images/products/defaults/CANDLE-LAV-001.png", 0, 0, "Nến oải hương"),
        new("/images/lumi/relax/evening-reading.webp", 0, 0, "Buổi tối bên sách và nến"),
        new("/images/lumi/about/scents.webp", 0, 0, "Những hũ nến Lumi"),
        new("/images/lumi/story.jpg", 0, 0, "Góc nhỏ của Lumi")
    ];

    // The default follows the existing mounted media volume, in its own subdirectory.
    private readonly string directory = Path.GetFullPath(configuration["BlogImages:Directory"] ??
        Path.Combine(configuration["ProductImages:Directory"] ?? "App_Data/product-images", "blog"), environment.ContentRootPath);

    public async Task<BlogMedia> SaveAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null) throw BlogRequestException.Invalid("Hãy chọn một ảnh.");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var bitmap = ProductImageStore.Decode(file, out var origin);
            using var data = ProductImageStore.Encode(bitmap, origin);
            using var image = SKImage.FromEncodedData(data);
            var now = clock.GetUtcNow();
            var fileName = $"{Guid.NewGuid():N}.webp";
            var parts = $"{now:yyyy/MM}/{fileName}";
            var path = Path.Combine(directory, parts);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var staging = path + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(staging, data.ToArray(), cancellationToken);
                File.Move(staging, path);
            }
            finally
            {
                File.Delete(staging);
            }
            return new BlogMedia(Prefix + parts, image.Width, image.Height);
        }
        catch (ArgumentException error)
        {
            throw BlogRequestException.Invalid(error.Message);
        }
    }

    public IReadOnlyList<BlogMedia> List()
    {
        if (!Directory.Exists(directory)) return Bundled;

        var uploaded = new DirectoryInfo(directory).EnumerateFiles("*.webp",
                new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 2 })
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Take(80)
            .Select(file => new BlogMedia(Prefix + Path.GetRelativePath(directory, file.FullName).Replace('\\', '/'), 0, 0));
        return Bundled.Concat(uploaded).ToArray();
    }

    public bool Exists(string? src)
    {
        if (string.IsNullOrEmpty(src)) return false;
        return Bundled.Any(cover => cover.Src == src.TrimStart('~')) ||
            (TryResolve(src, out var path) && File.Exists(path));
    }

    public IResult Open(int year, int month, string fileName, HttpContext context)
    {
        if (!TryResolve($"{Prefix}{year:D4}/{month:D2}/{fileName}", out var path) ||
            !File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            return Results.NotFound();

        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, "image/webp");
    }

    private bool TryResolve(string src, out string path)
    {
        path = "";
        if (!src.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var parts = src[Prefix.Length..].Split('/');
        if (parts.Length != 3 || parts[0].Length != 4 || parts[1].Length != 2 ||
            !int.TryParse(parts[0], out var year) || year < 2000 || year > 9999 ||
            !int.TryParse(parts[1], out var month) || month is < 1 or > 12 ||
            parts[0] != $"{year:D4}" || parts[1] != $"{month:D2}" ||
            parts[2].Length != 37 || !parts[2].EndsWith(".webp", StringComparison.Ordinal) ||
            !Guid.TryParseExact(parts[2][..32], "N", out var key))
            return false;
        path = Path.Combine(directory, $"{year:D4}", $"{month:D2}", $"{key:N}.webp");
        return true;
    }
}
