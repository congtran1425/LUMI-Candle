using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LUMI_Candle.Models.Database;
using Microsoft.Extensions.Options;

namespace LUMI_Candle.Services.Checkout;

public sealed class ZaloPayOptions
{
    public bool Enabled { get; init; }
    public int AppId { get; init; }
    public string Key1 { get; init; } = string.Empty;
    public string Key2 { get; init; } = string.Empty;
    public string CallbackUrl { get; init; } = string.Empty;
}

public sealed class ZaloPayGateway(HttpClient http, IOptions<ZaloPayOptions> configuration)
{
    private readonly ZaloPayOptions options = configuration.Value;

    public bool IsConfigured => options.Enabled && options.AppId > 0 &&
        options.Key1.Length >= 16 && options.Key2.Length >= 16 &&
        Uri.TryCreate(options.CallbackUrl, UriKind.Absolute, out var callback) &&
        callback.Scheme == Uri.UriSchemeHttps && callback.UserInfo.Length == 0;

    public async Task<ZaloPayCreateResult> CreateAsync(ZaloPayPayment payment, CancellationToken cancellationToken)
    {
        var appId = options.AppId.ToString(CultureInfo.InvariantCulture);
        var amount = payment.Order.TotalAmount!.Value.ToString("0", CultureInfo.InvariantCulture);
        var appTime = new DateTimeOffset(DateTime.SpecifyKind(payment.Order.OrderDate, DateTimeKind.Utc))
            .ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        const string appUser = "lumi-checkout";
        const string items = "[]";
        const string embedData = """{"preferred_payment_method":["vietqr"]}""";
        var mac = Sign(options.Key1, string.Join('|', appId, payment.AppTransactionId, appUser, amount, appTime, embedData, items));

        return await PostAsync<ZaloPayCreateResult>("v2/create", new()
        {
            ["app_id"] = appId,
            ["app_trans_id"] = payment.AppTransactionId,
            ["app_user"] = appUser,
            ["app_time"] = appTime,
            ["amount"] = amount,
            ["description"] = $"LUMI Candle {payment.Order.OrderCode}",
            ["embed_data"] = embedData,
            ["item"] = items,
            ["bank_code"] = string.Empty,
            ["callback_url"] = options.CallbackUrl,
            ["expire_duration_seconds"] = "900",
            ["mac"] = mac
        }, cancellationToken);
    }

    public Task<ZaloPayQueryResult> QueryAsync(string transactionId, CancellationToken cancellationToken)
    {
        var appId = options.AppId.ToString(CultureInfo.InvariantCulture);
        return PostAsync<ZaloPayQueryResult>("v2/query", new()
        {
            ["app_id"] = appId,
            ["app_trans_id"] = transactionId,
            ["mac"] = Sign(options.Key1, string.Join('|', appId, transactionId, options.Key1))
        }, cancellationToken);
    }

    public ZaloPayConfirmation? ReadCallback(ZaloPayCallback callback)
    {
        if (!IsConfigured || callback.Type is not (null or 1) || string.IsNullOrEmpty(callback.Data) || callback.Mac?.Length != 64)
            return null;

        try
        {
            var supplied = Convert.FromHexString(callback.Mac);
            var signed = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Key2), Encoding.UTF8.GetBytes(callback.Data));
            if (!CryptographicOperations.FixedTimeEquals(signed, supplied))
                return null;

            var payment = JsonSerializer.Deserialize<ZaloPayConfirmation>(callback.Data, JsonSerializerOptions.Web);
            return payment is { AppTransactionId.Length: 39, ProviderTransactionId: > 0, Amount: > 0 } &&
                   payment.AppId == options.AppId ? payment : null;
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return null;
        }
    }

    internal static string? ValidPaymentUrl(string? value) =>
        value is { Length: <= 1024 } &&
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
        url.IsDefaultPort && url.UserInfo.Length == 0 &&
        url.IdnHost.EndsWith(".zalopay.vn", StringComparison.OrdinalIgnoreCase)
            ? url.AbsoluteUri
            : null;

    private async Task<T> PostAsync<T>(string path, Dictionary<string, string> fields, CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync(path, content, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
            ?? throw new JsonException("ZaloPay returned an empty response.");
    }

    private static string Sign(string key, string data) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(data)));
}

public sealed record ZaloPayCallback(string? Data, string? Mac, int? Type);

public sealed record ZaloPayConfirmation(
    [property: JsonPropertyName("app_id")] int AppId,
    [property: JsonPropertyName("app_trans_id")] string AppTransactionId,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("zp_trans_id")] long ProviderTransactionId);

public sealed record ZaloPayCreateResult(
    [property: JsonPropertyName("return_code")] int ReturnCode,
    [property: JsonPropertyName("sub_return_code")] int? SubReturnCode,
    [property: JsonPropertyName("qr_code")] string? QrCode,
    [property: JsonPropertyName("order_url")] string? OrderUrl);

public sealed record ZaloPayQueryResult(
    [property: JsonPropertyName("return_code")] int ReturnCode,
    [property: JsonPropertyName("sub_return_code")] int? SubReturnCode,
    [property: JsonPropertyName("is_processing")] bool? IsProcessing,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("zp_trans_id")] long ProviderTransactionId)
{
    public bool CannotBePaid => ReturnCode == 2 && IsProcessing != true && SubReturnCode is -54 or -63 or -101 or -217 or -332 or -333;
}
