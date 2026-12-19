using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using LUMI_Candle.Models.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services.Catalog;

public enum CatalogTaxonomyType { Categories, ScentGroups }

public sealed record CatalogTaxonomyRow(int Id, string Name, string? Description, string? Notes,
    string? ColorHex, bool IsActive, int SortOrder, int ProductCount);

public sealed record CatalogTaxonomyInput(string? Name, string? Description, string? Notes, string? ColorHex,
    bool? IsActive);

public sealed record CatalogTaxonomyOrder(int[]? Ids);

public sealed record CatalogTaxonomyPage(bool IsScentGroups, IReadOnlyList<CatalogTaxonomyRow> Rows,
    int CategoryCount, int ScentGroupCount);

public sealed class CatalogTaxonomyException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed partial class CatalogTaxonomyService(ApplicationDbContext db, TimeProvider clock)
{
    public async Task<IReadOnlyList<CatalogTaxonomyRow>> ListAsync(CatalogTaxonomyType type, CancellationToken token) =>
        type == CatalogTaxonomyType.Categories
            ? await db.Categories.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ThenBy(x => x.CategoryId)
                .Select(x => new CatalogTaxonomyRow(x.CategoryId, x.Name, x.Description, null, null,
                    x.IsActive, x.SortOrder, x.Products.Count)).ToListAsync(token)
            : await db.ScentGroups.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ThenBy(x => x.ScentGroupId)
                .Select(x => new CatalogTaxonomyRow(x.ScentGroupId, x.Name, x.Description, x.Notes, x.ColorHex,
                    x.IsActive, x.SortOrder, x.Products.Count)).ToListAsync(token);

    public async Task<CatalogTaxonomyPage> GetPageAsync(CatalogTaxonomyType type, CancellationToken token)
    {
        var rows = await ListAsync(type, token);
        var scentGroups = type == CatalogTaxonomyType.ScentGroups;
        return new CatalogTaxonomyPage(scentGroups, rows,
            scentGroups ? await db.Categories.CountAsync(token) : rows.Count,
            scentGroups ? rows.Count : await db.ScentGroups.CountAsync(token));
    }

    public Task SaveAsync(CatalogTaxonomyType type, int? id, CatalogTaxonomyInput input, CancellationToken token)
    {
        var name = ReadText(input.Name, 100, "Tên") ?? throw Invalid("Hãy nhập tên.");
        var description = ReadText(input.Description, 500, "Mô tả");
        var notes = ReadText(input.Notes, 200, "Nốt hương tiêu biểu");
        var color = ReadText(input.ColorHex, 7, "Màu nhãn")?.ToLowerInvariant();
        if (type == CatalogTaxonomyType.Categories && (notes is not null || color is not null))
            throw Invalid("Chỉ nhóm hương mới có nốt hương và màu nhãn.");
        if (color is not null && !HexColor().IsMatch(color))
            throw Invalid("Màu nhãn phải có định dạng #RRGGBB.");
        var active = input.IsActive ?? throw Invalid("Hãy chọn trạng thái hiển thị.");

        return MutateAsync(type, (rows, now) =>
        {
            if (rows.Any(row => row.Id != id && string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw DuplicateName();
            var row = id is int key ? Find(rows, key) : Create(type);
            if (!active) EnsureVisibleRow(rows, row.Id);
            row.Name = name;
            row.Description = description;
            row.IsActive = active;
            row.UpdatedAt = now;
            if (row is ScentGroup scent)
            {
                scent.Notes = notes;
                scent.ColorHex = color;
            }

            if (id is null)
            {
                row.CreatedAt = now;
                row.SortOrder = rows.Count == 0 ? 0 : rows.Max(item => item.SortOrder) + 1;
                db.Add(row);
            }

            return Task.CompletedTask;
        }, token);
    }

    public Task ToggleAsync(CatalogTaxonomyType type, int id, CancellationToken token) =>
        MutateAsync(type, (rows, now) =>
        {
            var row = Find(rows, id);
            if (row.IsActive) EnsureVisibleRow(rows, id);
            row.IsActive = !row.IsActive;
            row.UpdatedAt = now;
            return Task.CompletedTask;
        }, token);

    public async Task DeleteAsync(CatalogTaxonomyType type, int id, CancellationToken token)
    {
        try
        {
            await MutateAsync(type, async (rows, _) =>
            {
                var row = Find(rows, id);
                var productCount = await CountProductsAsync(type, id, token);
                if (productCount != 0) throw Referenced(type, productCount);
                EnsureVisibleRow(rows, id);
                db.Remove(row);
            }, token);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 547 })
        {
            throw Referenced(type, await CountProductsAsync(type, id, token));
        }
    }

    public Task ReorderAsync(CatalogTaxonomyType type, int[]? ids, CancellationToken token)
    {
        if (ids is null || ids.Length == 0 || ids.Distinct().Count() != ids.Length)
            throw Invalid("Thứ tự phải có đủ các mục và không được trùng.");

        return MutateAsync(type, (rows, now) =>
        {
            var byId = rows.ToDictionary(row => row.Id);
            if (ids.Length != rows.Count || ids.Any(id => !byId.ContainsKey(id)))
                throw Invalid("Danh sách vừa thay đổi. Hãy tải lại trước khi sắp xếp.");
            for (var index = 0; index < ids.Length; index++)
            {
                var row = byId[ids[index]];
                if (row.SortOrder == index) continue;
                row.SortOrder = index;
                row.UpdatedAt = now;
            }
            return Task.CompletedTask;
        }, token);
    }

    // Catalog edits share the lock so a taxonomy write cannot invalidate an assignment during a save.
    internal static async Task LockAsync(ApplicationDbContext db, bool exclusive, CancellationToken token)
    {
        var mode = exclusive ? "Exclusive" : "Shared";
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = N'LumiCatalogTaxonomy', @LockMode = {mode},
                    @LockOwner = N'Transaction', @LockTimeout = 5000;
                IF @result < 0 THROW 51038, N'Catalog taxonomy write lock unavailable.', 1;
                """, token);
        }
        catch (SqlException exception) when (exception.Number == 51038)
        {
            throw new DbUpdateConcurrencyException("Danh mục đang được cập nhật. Vui lòng thử lại.", exception);
        }
    }

    private async Task MutateAsync(CatalogTaxonomyType type,
        Func<IReadOnlyList<ICatalogTaxonomyItem>, DateTime, Task> change, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await LockAsync(db, true, token);
        IReadOnlyList<ICatalogTaxonomyItem> rows = type == CatalogTaxonomyType.Categories
            ? await db.Categories.ToListAsync(token)
            : await db.ScentGroups.ToListAsync(token);
        await change(rows, clock.GetUtcNow().UtcDateTime);
        try
        {
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw DuplicateName();
        }
    }

    private Task<int> CountProductsAsync(CatalogTaxonomyType type, int id, CancellationToken token) =>
        type == CatalogTaxonomyType.Categories
            ? db.Products.CountAsync(product => product.CategoryId == id, token)
            : db.Products.CountAsync(product => product.ScentGroupId == id, token);

    private static ICatalogTaxonomyItem Create(CatalogTaxonomyType type) =>
        type == CatalogTaxonomyType.Categories ? new Category() : new ScentGroup();

    private static ICatalogTaxonomyItem Find(IReadOnlyList<ICatalogTaxonomyItem> rows, int id) =>
        rows.FirstOrDefault(row => row.Id == id) ??
            throw new CatalogTaxonomyException(StatusCodes.Status404NotFound, "Không tìm thấy mục này.");

    private static string? ReadText(string? raw, int max, string label)
    {
        var text = raw?.Trim();
        if (text?.Length > max) throw Invalid($"{label} không được dài quá {max} ký tự.");
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static void EnsureVisibleRow(IReadOnlyList<ICatalogTaxonomyItem> rows, int id)
    {
        if (!rows.Any(row => row.Id != id && row.IsActive))
            throw new CatalogTaxonomyException(StatusCodes.Status409Conflict, "Cần giữ ít nhất một mục đang hiện.");
    }

    private static CatalogTaxonomyException Invalid(string message) => new(StatusCodes.Status400BadRequest, message);
    private static CatalogTaxonomyException DuplicateName() => new(StatusCodes.Status409Conflict, "Tên này đã được dùng.");
    private static CatalogTaxonomyException Referenced(CatalogTaxonomyType type, int productCount)
    {
        var destination = type == CatalogTaxonomyType.Categories ? "danh mục" : "nhóm hương";
        var count = productCount > 0 ? $"còn {productCount} sản phẩm" : "còn sản phẩm";
        return new(StatusCodes.Status409Conflict,
            $"Không xóa được vì {count}. Hãy chuyển sản phẩm sang {destination} khác, hoặc chọn Ẩn.");
    }

    [GeneratedRegex(@"\A#[0-9a-f]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexColor();
}
