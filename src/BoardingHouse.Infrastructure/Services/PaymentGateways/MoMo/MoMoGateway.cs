using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.PaymentGateways;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

// Docs: https://developers.momo.vn/v3/docs/payment/api/wallet/onetime (One-Time Payment, /v2/gateway/api/create, IPN).
// Unlike VNPay, starting a payment is a server-to-server call: MoMo creates the order and answers its payUrl.
public class MoMoGateway(HttpClient httpClient, IOptions<MoMoOptions> options) : IPaymentGateway
{
    public const string HttpClientName = "MoMo";
    public const string CreatePath = "/v2/gateway/api/create";
    public const string SuccessCode = "0";
    public const decimal MinAmount = 1_000m;
    public const decimal MaxAmount = 50_000_000m;

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    // Not a result yet: 1000 waiting for the user, 7000 / 7002 processing, 8000 waiting for the user to confirm again,
    // 9000 authorized but not captured (only with autoCapture = false, which is never sent)
    private static readonly HashSet<string> InProgressCodes = ["1000", "7000", "7002", "8000", "9000"];

    private const string MaskedValue = "***";
    private const int MaxStoredBodyLength = 2000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public PaymentGateway Gateway => PaymentGateway.Momo;

    public static string OrderIdOf(Guid paymentId) => paymentId.ToString("N");

    public async Task<GatewayCheckout> CreateCheckoutAsync(
        GatewayCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Amount is < MinAmount or > MaxAmount)
        {
            throw new PaymentGatewayException(
                $"Amount is outside MoMo's allowed range ({MinAmount:0} - {MaxAmount:0} VND)", isTimeout: false);
        }

        var accessKey = request.Credentials.AccessKey
            ?? throw new PaymentGatewayException("MoMo access key is not configured", isTimeout: false);

        var settings = options.Value;
        var orderId = OrderIdOf(request.PaymentId);
        var amount = decimal.ToInt64(request.Amount);
        var orderExpireTime = (int)Math.Ceiling((request.ExpiresAt - request.CreatedAt).TotalMinutes);

        var fields = new Dictionary<string, string>
        {
            ["partnerCode"] = request.Credentials.MerchantCode,
            ["requestId"] = orderId,
            ["amount"] = amount.ToString(CultureInfo.InvariantCulture),
            ["orderId"] = orderId,
            ["orderInfo"] = request.OrderInfo,
            ["redirectUrl"] = GatewayReturnUrl.For(settings.RedirectUrl, request.InvoiceId),
            ["ipnUrl"] = settings.IpnUrl,
            ["requestType"] = settings.RequestType,
            ["extraData"] = "",
            ["lang"] = settings.Lang
        };
        var signature = MoMoSignature.Sign(
            MoMoSignature.BuildData(MoMoSignature.CreateFields, fields, accessKey), request.Credentials.Secret);

        var body = new CreateOrderBody(
            fields["partnerCode"], orderId, amount, orderId, fields["orderInfo"], fields["redirectUrl"], fields["ipnUrl"],
            settings.RequestType, ExtraData: "", fields["lang"], orderExpireTime, signature);
        var requestPayload = ToJson(new Dictionary<string, string>(fields)
        {
            ["orderExpireTime"] = orderExpireTime.ToString(CultureInfo.InvariantCulture),
            [MoMoSignature.SignatureField] = MaskedValue
        });

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                new Uri(new Uri(settings.BaseUrl), CreatePath), body, JsonOptions, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return ReadCreateResponse(response.StatusCode, text, requestPayload);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PaymentGatewayException("MoMo did not answer in time", isTimeout: true, requestPayload, innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            // MoMo may have created the order before the connection broke: kept pending like a timeout
            throw new PaymentGatewayException("MoMo could not be reached", isTimeout: true, requestPayload, innerException: ex);
        }
    }

    public GatewayCallbackData ParseCallback(GatewayCallback callback)
    {
        var fields = ReadCallbackFields(callback);

        Guid? paymentId = fields.TryGetValue("orderId", out var orderId) && Guid.TryParseExact(orderId, "N", out var id)
            ? id
            : null;

        decimal? amount = fields.TryGetValue("amount", out var rawAmount)
            && long.TryParse(rawAmount, NumberStyles.None, CultureInfo.InvariantCulture, out var vnd)
                ? vnd
                : null;

        var resultCode = fields.GetValueOrDefault("resultCode");
        var isSuccess = resultCode == SuccessCode;
        var transId = fields.GetValueOrDefault("transId");

        return new GatewayCallbackData(
            paymentId,
            isSuccess && transId is { Length: > 0 and <= PaymentTransaction.GatewayTransactionIdMaxLength } ? transId : null,
            amount,
            isSuccess,
            ToJson(Masked(fields)),
            IsInProgress: resultCode is not null && InProgressCodes.Contains(resultCode),
            PaidAt: ParseTime(fields.GetValueOrDefault("responseTime")));
    }

    private static DateTimeOffset? ParseTime(string? unixMilliseconds) =>
        long.TryParse(unixMilliseconds, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
                ? DateTimeOffset.FromUnixTimeMilliseconds(value)
                : null;

    public bool VerifyCallback(GatewayCallback callback, GatewayCredentials credentials)
    {
        var fields = ReadCallbackFields(callback);

        return credentials.AccessKey is { } accessKey
            && fields.GetValueOrDefault("partnerCode") == credentials.MerchantCode
            && MoMoSignature.Verify(fields, accessKey, credentials.Secret);
    }

    // 204 for every decided outcome, even a rejected one: a resend changes nothing. Only Error (rolled back) is
    // non-2xx, so MoMo sends the IPN again.
    public GatewayHttpResponse BuildCallbackResponse(GatewayCallbackOutcome outcome) =>
        outcome == GatewayCallbackOutcome.Error
            ? new((int)HttpStatusCode.InternalServerError, ContentType: null, Body: null)
            : new((int)HttpStatusCode.NoContent, ContentType: null, Body: null);

    private static GatewayCheckout ReadCreateResponse(HttpStatusCode status, string text, string requestPayload)
    {
        var fields = TryReadFields(text);
        if (fields is null || !fields.ContainsKey("resultCode"))
        {
            // No result code: a 5xx may still have created the order, so it is handled like a timeout
            throw new PaymentGatewayException(
                $"MoMo answered HTTP {(int)status} without a result",
                isTimeout: (int)status >= 500,
                requestPayload,
                ToJson(new Dictionary<string, string>
                {
                    ["httpStatus"] = ((int)status).ToString(CultureInfo.InvariantCulture),
                    ["body"] = text.Length > MaxStoredBodyLength ? text[..MaxStoredBodyLength] : text
                }));
        }

        var responsePayload = ToJson(Masked(fields));
        var resultCode = fields.GetValueOrDefault("resultCode");
        var payUrl = fields.GetValueOrDefault("payUrl");

        if (resultCode != SuccessCode || string.IsNullOrEmpty(payUrl))
        {
            throw new PaymentGatewayException(
                $"MoMo refused the payment ({resultCode}: {fields.GetValueOrDefault("message")})",
                isTimeout: false, requestPayload, responsePayload);
        }

        return new GatewayCheckout(payUrl, requestPayload, responsePayload);
    }

    // The IPN posts JSON; the redirect brings the same fields as a query string, which the return page posts back
    private static IReadOnlyDictionary<string, string> ReadCallbackFields(GatewayCallback callback) =>
        callback.Body is { } body ? TryReadFields(body) ?? [] : callback.Query;

    // Numbers keep their JSON text ("amount": 3000000 → "3000000"), which is what MoMo signs
    private static Dictionary<string, string>? TryReadFields(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                fields[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString()!,
                    JsonValueKind.Null => "",
                    _ => property.Value.GetRawText()
                };
            }

            return fields;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> Masked(IReadOnlyDictionary<string, string> fields) =>
        fields.ToDictionary(
            f => f.Key,
            f => f.Key is MoMoSignature.SignatureField or MoMoSignature.AccessKeyField ? MaskedValue : f.Value);

    private static string ToJson(IReadOnlyDictionary<string, string> fields) =>
        JsonSerializer.Serialize(new SortedDictionary<string, string>(
            fields.ToDictionary(f => f.Key, f => f.Value), StringComparer.Ordinal));

    private sealed record CreateOrderBody(
        string PartnerCode,
        string RequestId,
        long Amount,
        string OrderId,
        string OrderInfo,
        string RedirectUrl,
        string IpnUrl,
        string RequestType,
        string ExtraData,
        string Lang,
        int OrderExpireTime,
        string Signature);
}
