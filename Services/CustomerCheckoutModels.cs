using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace LUMI_Candle.Services;

public sealed class CustomerCheckoutSubmission
{
    [Required]
    public Guid CheckoutRequestId { get; init; }

    public bool ReplayOnly { get; init; }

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
