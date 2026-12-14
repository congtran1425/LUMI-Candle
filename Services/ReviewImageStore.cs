namespace LUMI_Candle.Services;

public sealed class ReviewImageStore(string directory)
{
    private const string Prefix = "/media/reviews/";
    private readonly ProductImageStore images = new(directory);

    public static string Url(Guid key) => $"{Prefix}{key:N}.webp";

    public async Task<string> SaveAsync(IFormFile file, CancellationToken cancellationToken)
    {
        var path = await images.SaveAsync(file, cancellationToken);
        return Prefix + path[(path.LastIndexOf('/') + 1)..];
    }

    public IResult Open(Guid key) => images.Open(key);

    public void Delete(string path)
    {
        if (!path.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var key) || path != Url(key))
            return;

        try { images.Delete(key); }
        catch (KeyNotFoundException) { }
    }

    public static string[] Paths(string? paths) =>
        paths?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
}
