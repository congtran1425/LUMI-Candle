using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LUMI_Candle.Services.Checkout;

public sealed class CheckoutAddressInput
{
    [Required(ErrorMessage = "Nhập họ tên người nhận."), StringLength(150, MinimumLength = 2, ErrorMessage = "Họ tên cần từ 2 đến 150 ký tự.")]
    public string RecipientName { get; init; } = string.Empty;

    [Required(ErrorMessage = "Nhập số điện thoại."), StringLength(25, ErrorMessage = "Số điện thoại quá dài.")]
    public string Phone { get; init; } = string.Empty;

    [Required(ErrorMessage = "Nhập email."), EmailAddress(ErrorMessage = "Email chưa đúng định dạng."), StringLength(256, ErrorMessage = "Email quá dài.")]
    public string Email { get; init; } = string.Empty;

    [Required(ErrorMessage = "Chọn tỉnh hoặc thành phố."), StringLength(2)]
    public string ProvinceCode { get; init; } = string.Empty;

    [Required(ErrorMessage = "Chọn xã hoặc phường."), StringLength(5)]
    public string WardCode { get; init; } = string.Empty;

    // Existing clients can still replay an order entered with separate street and house fields.
    [StringLength(160, ErrorMessage = "Tên đường hoặc thôn, ấp quá dài.")]
    public string? Street { get; init; }

    [Required(ErrorMessage = "Nhập số nhà hoặc địa chỉ cụ thể."), StringLength(220, ErrorMessage = "Địa chỉ cụ thể quá dài.")]
    public string AddressLine { get; init; } = string.Empty;
}

public sealed record CheckoutAddress(string RecipientName, string Phone, string Email, string ShippingAddress);

public sealed record ShippingOption(string Code, string Name, decimal Fee);

public sealed record CheckoutDelivery(string Email, ShippingOption Shipping, string PaymentMethod, decimal ExpectedFee);

public sealed partial class DeliveryCatalog(IWebHostEnvironment environment)
{
    public const string DataPath = "data/vietnam-delivery-areas.json";

    private readonly Lazy<IReadOnlyDictionary<string, DeliveryProvince>> provinces = new(() =>
    {
        using var file = File.OpenRead(Path.Combine(environment.WebRootPath, DataPath));
        var data = JsonSerializer.Deserialize<DeliveryData>(file, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Checkout address data could not be read.");
        return data.Provinces.ToDictionary(province => province.Code, StringComparer.Ordinal);
    });

    public static IReadOnlyList<ShippingOption> ShippingOptions { get; } = Array.AsReadOnly<ShippingOption>(
        [new("standard", "Giao tiêu chuẩn", 30_000m), new("express", "Giao nhanh", 50_000m)]);

    public CheckoutAddress Validate(CheckoutAddressInput input)
    {
        var name = input.RecipientName.Trim();
        var email = input.Email.Trim();
        var addressLine = input.AddressLine.Trim();
        if (name.Length < 2 || addressLine.Length == 0)
            throw new ArgumentException("Nhập đầy đủ họ tên và địa chỉ cụ thể của người nhận.");

        var phone = PhoneSeparators().Replace(input.Phone.Trim(), string.Empty);
        if (phone.StartsWith("+84", StringComparison.Ordinal))
            phone = "0" + phone[3..];
        if (!VietnamesePhone().IsMatch(phone))
            throw new ArgumentException("Nhập số điện thoại Việt Nam gồm 10 chữ số hoặc dùng mã +84.");

        if (!provinces.Value.TryGetValue(input.ProvinceCode, out var province) ||
            province.Wards.FirstOrDefault(ward => ward.Code == input.WardCode) is not { } ward)
            throw new ArgumentException("Chọn xã hoặc phường thuộc đúng tỉnh, thành phố.");

        var parts = new[] { addressLine, input.Street?.Trim(), ward.Name, province.Name };
        var shippingAddress = string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part)));
        if (shippingAddress.Length > 500)
            throw new ArgumentException("Địa chỉ nhận hàng quá dài. Hãy rút gọn tên đường hoặc địa chỉ cụ thể.");

        return new CheckoutAddress(name, phone, email, shippingAddress);
    }

    [GeneratedRegex(@"[ .()-]")]
    private static partial Regex PhoneSeparators();

    [GeneratedRegex(@"^0[1-9][0-9]{8}$")]
    private static partial Regex VietnamesePhone();

    private sealed record DeliveryData(DeliveryProvince[] Provinces);
    private sealed record DeliveryProvince(string Code, string Name, DeliveryWard[] Wards);
    private sealed record DeliveryWard(string Code, string Name);
}
