namespace LUMI_Candle.Models;

public sealed class RelaxPageModel
{
    public IReadOnlyList<RelaxSound> Sounds { get; init; } = [];
    public IReadOnlyList<RelaxArticle> Articles { get; init; } = [];

    public static RelaxPageModel Create() => new()
    {
        Sounds =
        [
            new("rain", "Tiếng mưa",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M7 15a4 4 0 0 1 .5-8A5.5 5.5 0 0 1 18 8a3.5 3.5 0 0 1 0 7z\"/><path d=\"M8 18l-1 2M12 18l-1 2M16 18l-1 2\"/></svg>",
                "~/media/audio/rain.mp3", "~/media/video/rain.mp4", "Đang phát: Mưa đêm bên hiên nhà"),
            new("fire", "Lửa tí tách",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M12 3c1 3 5 5 5 10a5 5 0 0 1-10 0c0-2 1-3.5 2-4.5 0 2 1 3 2 3 0-3-1-5 1-8.5z\"/></svg>",
                "~/media/audio/fire.mp3", "~/media/video/fire.mp4", "Đang phát: Lửa củi tí tách"),
            new("music", "Nhạc nhẹ",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M9 18V5l11-2v13\"/><circle cx=\"6\" cy=\"18\" r=\"3\"/><circle cx=\"17\" cy=\"16\" r=\"3\"/></svg>",
                "~/media/audio/music.mp3", "~/media/video/music.mp4", "Đang phát: Nhạc nhẹ buổi tối"),
            new("none", "Yên lặng",
                "<svg viewBox=\"0 0 24 24\" class=\"i\"><path d=\"M11 5 6 9H3v6h3l5 4z\"/><path d=\"m22 9-6 6M16 9l6 6\"/></svg>",
                null, null, "Yên lặng, chỉ có ánh nến")
        ],
        Articles =
        [
            new(
                "Một khoảng nghỉ sau giờ làm",
                "mot-khoang-nghi-sau-gio-lam",
                "Chăm sóc tinh thần",
                "Khép lại một ngày dài bằng một khoảng lặng nhỏ, nơi bạn không cần vội vàng làm thêm điều gì.",
                [
                    "Khi tan làm, đôi khi cơ thể đã rời khỏi bàn làm việc nhưng tâm trí vẫn mắc lại trong danh sách những việc chưa xong. Hãy dành vài phút để chuyển nhịp: đặt điện thoại xuống, mở cửa sổ và thắp một ngọn nến ở nơi an toàn.",
                    "Ngồi thoải mái, thả lỏng vai rồi hít vào chậm rãi. Khi thở ra, thử để những suy nghĩ về công việc lùi lại phía sau. Bạn không cần làm cho đầu óc trống rỗng; chỉ cần nhận ra mình đang ở đây, trong căn phòng quen thuộc, và ngày làm việc đã khép lại.",
                    "Một khoảng nghỉ ngắn như vậy có thể trở thành dấu mốc dịu dàng giữa công việc và buổi tối riêng của bạn. Chọn mùi hương nhẹ, ánh sáng vừa đủ và để bản thân nghỉ ngơi theo cách phù hợp nhất."
                ],
                "~/images/lumi/about/candle.jpg", 4, true),
            new(
                "Chọn mùi hương cho góc đọc sách",
                "chon-mui-huong-cho-goc-doc-sach",
                "Mẹo dùng nến",
                "Một hương thơm dịu nhẹ và ánh sáng ấm có thể giúp góc đọc sách trở nên dễ chịu hơn.",
                [
                    "Bắt đầu bằng diện tích căn phòng và thời lượng bạn thường đọc. Với góc nhỏ, hãy chọn mùi thoảng nhẹ để hương không lấn át trang sách. Oải hương, gỗ đàn hương hoặc một chút hương trà thường hợp với những buổi đọc chậm.",
                    "Đặt nến trên bề mặt phẳng, cách sách, rèm và giấy một khoảng an toàn. Trước khi thắp, cắt bấc còn khoảng 5 mm; lần đốt đầu tiên nên đủ lâu để bề mặt sáp tan đều đến gần thành hũ.",
                    "Nếu bạn nhạy cảm với hương thơm, hãy thử đốt trong thời gian ngắn và mở cửa thông thoáng. Góc đọc sách dễ chịu nhất vẫn là nơi bạn thấy thoải mái và an toàn."
                ],
                "~/images/products/defaults/CANDLE-LAV-001.png", 3, false),
            new(
                "Một buổi tối chậm lại",
                "mot-buoi-toi-cham-lai",
                "Câu chuyện Lumi",
                "Một tách trà, vài trang sách và ánh nến ấm — đôi khi một buổi tối trọn vẹn chỉ cần những điều giản dị.",
                [
                    "Lumi hình dung một buổi tối bình yên bắt đầu khi bạn cho phép mình làm mọi việc chậm hơn một chút. Pha một tách trà, chọn cuốn sách đang đọc dở và tắt bớt những nguồn sáng không cần thiết.",
                    "Thắp nến ở vị trí vững chắc, tránh luồng gió và luôn ở gần để trông chừng. Khi đã tìm được tư thế thoải mái, hãy đọc vài trang mà không đặt mục tiêu phải đọc thật nhanh hay thật nhiều.",
                    "Những nghi thức nhỏ không cần hoàn hảo. Chúng chỉ nhắc ta dành một phần buổi tối cho chính mình, để ngày mới bắt đầu bằng một tâm trí nhẹ nhàng hơn."
                ],
                "~/images/lumi/relax/evening-reading.webp", 3, false)
        ]
    };
}

public sealed record RelaxSound(
    string Key,
    string Label,
    string IconSvg,
    string? AudioUrl,
    string? VideoUrl,
    string NowPlayingText);

public sealed record RelaxArticle(
    string Title,
    string Slug,
    string Category,
    string Excerpt,
    IReadOnlyList<string> Content,
    string ImageUrl,
    int ReadMinutes,
    bool IsFeatured);
