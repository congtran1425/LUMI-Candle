using System.ComponentModel.DataAnnotations;
using LUMI_Candle.Services.Checkout;
using System.Text.Json.Serialization;

namespace LUMI_Candle.Services;

public sealed class CustomerCheckoutSubmission
{
    [Required]
    public Guid CheckoutRequestId { get; init; }

    public bool ReplayOnly { get; init; }

    public CheckoutAddressInput? Delivery { get; init; }

    [StringLength(24)]
    public string? ShippingMethodCode { get; init; }

    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public decimal? ExpectedShippingFee { get; init; }

    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public decimal? ExpectedMerchandiseSubtotal { get; init; }

    [StringLength(10)]
    public string? PaymentMethod { get; init; }

    [StringLength(32)]
    public string? VoucherCode { get; init; }

    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public decimal? ExpectedVoucherDiscount { get; init; }

    [Required, StringLength(150, MinimumLength = 2)]
    public string RecipientName { get; init; } = string.Empty;

    [Required, RegularExpression("^0\\d{9}$")]
    public string Phone { get; init; } = string.Empty;

    [Required, StringLength(500, MinimumLength = 10)]
    public string ShippingAddress { get; init; } = string.Empty;

    [StringLength(500)]
    public string? Note { get; init; }

    [Required, MinLength(1)]
    public IReadOnlyCollection<CustomerCheckoutLine> Items { get; init; } = [];
}

public sealed class CustomerCheckoutLine
{
    [Range(1, int.MaxValue)]
    public int VariantId { get; init; }

    [Range(1, int.MaxValue)]
    public int Quantity { get; init; }

    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public decimal? ExpectedUnitPrice { get; init; }
}

public sealed class CustomerPromotionQuoteInput
{
    [StringLength(30)]
    public string? Phone { get; init; }

    [Required, MinLength(1), MaxLength(150)]
    public CustomerCheckoutLine[] Items { get; init; } = [];
}