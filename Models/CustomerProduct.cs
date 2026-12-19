using System.Globalization;
using LUMI_Candle.Services.Promotions;

namespace LUMI_Candle.Models;

public sealed record CustomerProduct(
    int Id,
    string Sku,
    string Name,
    string ScentGroup,
    string ScentLabel,
    string Description,
    (string Top, string Heart, string Base) Notes,
    IReadOnlyList<CustomerVariant> Variants)
{
    public string? CatalogImagePath { get; init; }
    public string ImagePath => CatalogImagePath ?? $"~/images/products/defaults/{Sku}.png";
    public string ScentText => ScentGroup == ScentLabel ? ScentGroup : $"{ScentGroup} · {ScentLabel}";
    public CustomerVariant StartingVariant => Variants.MinBy(variant => variant.Price)!;
    public decimal BasePrice => StartingVariant.Price;
}

public sealed record CustomerVariant(string Name, decimal Price, int Id = 0, int Stock = int.MaxValue,
    bool IsActive = true, string? ImagePath = null, bool IsCover = false)
{
    public EffectivePrice? PromotionPrice { get; init; }
    public decimal OriginalPrice => PromotionPrice?.OriginalPrice ?? Price;
}

public static class CustomerCatalog
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static readonly string[] FeaturedSkus =
        ["CANDLE-COF-005", "CANDLE-SAN-006", "CANDLE-BLD-009", "CANDLE-BLD-008", "CANDLE-BLD-007"];

    public static string FormatPrice(decimal price) => price.ToString("N0", Vietnamese) + "đ";

    public static IReadOnlyList<CustomerProduct> Products { get; } =
    [
        new(1, "CANDLE-LAV-001", "Nến Thơm Midnight Lavender", "Lavender", "Thảo mộc & Thư giãn",
            "Sự kết hợp êm dịu giữa tinh dầu hoa oải hương Pháp nguyên chất và cúc La Mã nhẹ nhàng, giúp xoa dịu căng thẳng và hỗ trợ giấc ngủ sâu.",
            ("Cam Bergamot", "Hoa Oải Hương, Cúc La Mã", "Xạ hương trắng"),
            [new("150g - Bấc cotton", 189000), new("150g - Bấc gỗ", 209000), new("250g - Bấc cotton", 249000), new("250g - Bấc gỗ", 269000)]),
        new(2, "CANDLE-VAN-002", "Nến Thơm Warm Vanilla Bean", "Vanilla", "Ngọt ngào & Ấm áp",
            "Hương thơm ngọt ngào, béo nhẹ của quả vani Madagascar hòa quyện cùng sữa hạnh nhân ấm áp, tạo cảm giác được vỗ về như ở trong một tiệm bánh nhỏ.",
            ("Hạnh nhân, Đường nâu", "Vani Madagascar", "Đậu Tonka, Gỗ đàn hương nhẹ"),
            [new("150g - Hũ trắng sữa", 179000), new("150g - Hũ trong suốt", 179000), new("250g - Hũ trắng sữa", 259000)]),
        new(3, "CANDLE-ROS-003", "Nến Thơm Velvet Damask Rose", "Rose", "Hương hoa lãng mạn",
            "Nét hiện đại, thanh khiết nhờ sự pha trộn giữa cánh hồng sớm mai và quả vải tươi mọng nước, đựng trong hũ gốm thủ công tối giản.",
            ("Quả vải, Tiêu hồng", "Hoa hồng Damask, Hoa mẫu đơn", "Gỗ tuyết tùng trắng"),
            [new("180g - Hũ gốm hồng nhám", 219000), new("280g - Hũ gốm hồng nhám", 299000)]),
        new(4, "CANDLE-CIT-004", "Nến Thơm Sunny Yuzu & Bergamot", "Citrus", "Tươi mát & Năng lượng",
            "Bùng nổ năng lượng tích cực với hương thanh yên (Yuzu) Nhật Bản kết hợp cùng vỏ cam Bergamot tươi mát, giúp tăng sự tỉnh táo khi học tập và làm việc.",
            ("Quả Yuzu, Chanh vàng", "Cam Bergamot, Lá bạc hà", "Trà xanh, Cỏ hương bài"),
            [new("150g - Bấc cotton", 169000), new("250g - Bấc gỗ", 249000)]),
        new(5, "CANDLE-COF-005", "Nến Thơm Saigon Morning Espresso", "Coffee", "Trầm ấm & Tập trung",
            "Tái hiện không khí quán cà phê sáng yên tĩnh với hương hạt Arabica rang mộc đậm đà, hòa cùng chút cacao đắng nhẹ và kem sữa.",
            ("Hạt cà phê Arabica rang", "Cacao nguyên chất, Hạt phỉ", "Vani đen, Caramel cháy nhẹ"),
            [new("150g - Hũ thủy tinh nâu", 189000), new("250g - Hũ thủy tinh nâu", 269000)]),
        new(6, "CANDLE-SAN-006", "Nến Thơm Zen Sandalwood & Cedar", "Sandalwood", "Hương gỗ sang trọng",
            "Chiều sâu tĩnh tại của rừng gỗ trầm ấm kết hợp giữa đàn hương Ấn Độ và tuyết tùng, lý tưởng để đọc sách, tập yoga hoặc thiền định.",
            ("Bạch đậu khấu, Nhục đậu khấu", "Gỗ đàn hương, Tuyết tùng", "Hổ phách, Rêu sồi"),
            [new("200g - Bấc gỗ", 239000), new("300g - Bấc gỗ", 329000)]),
        new(7, "CANDLE-BLD-007", "Nến Thơm White Peach & Oolong Tea", "Citrus", "Trái cây & Trà thanh mát",
            "Hương đào trắng giòn ngọt quyện cùng vị chát nhẹ thanh khiết của lá trà Ô Long cao sơn, mang lại bầu không khí trong trẻo cho phòng ngủ.",
            ("Đào trắng, Cam ngọt", "Trà Ô Long, Hoa nhài", "Xạ hương trắng"),
            [new("160g - Hũ mờ pastel", 195000), new("260g - Hũ mờ pastel", 275000)]),
        new(8, "CANDLE-BLD-008", "Nến Thơm Rainy Forest & Lemongrass", "Lavender", "Thảo mộc khử mùi",
            "Tinh dầu sả chanh Việt Nam kết hợp cùng hương thông xanh và đất ẩm sau mưa giúp thanh lọc không khí, khử mùi phòng hiệu quả.",
            ("Sả chanh, Lá khuynh diệp", "Lá thông, Hương thảo", "Cỏ hương bài, Rêu xanh"),
            [new("100g - Hũ thiếc du lịch", 119000), new("200g - Hũ thủy tinh", 189000)]),
        new(9, "CANDLE-BLD-009", "Nến Thơm Cozy Fireside & Tonka", "Vanilla", "Gỗ ngọt ấm áp",
            "Giao thoa giữa nét trầm ấm của gỗ thông tuyết và vị ngọt kem mịn của đậu Tonka, đựng trong hũ xi măng trắng vân mây đúc thủ công.",
            ("Quế thanh, Tiêu đen", "Gỗ thông, Khói gỗ nhẹ", "Đậu Tonka, Vani, Hổ phách"),
            [new("220g - Hũ Terrazzo", 249000), new("320g - Hũ Terrazzo", 339000)]),
        new(10, "CANDLE-GFT-010", "Bộ Quà Tặng Discovery Mini Gift Set", "Gift Set", "Combo 4 Mùi Hương Best-Seller",
            "Set 4 hũ nến mini (60g/hũ): Midnight Lavender, Warm Vanilla Bean, Velvet Damask Rose và Sunny Yuzu. Đóng hộp quà sang trọng kèm thiệp chúc mừng.",
            ("Đa tầng hương (4 mùi best-seller)", "Sáp đậu nành tự nhiên 100%", "Thời gian cháy tổng 50–60 giờ"),
            [new("Hộp Kraft thắt nơ lụa", 399000), new("Hộp cứng + Kéo cắt bấc & Diêm", 449000)])
    ];
}
