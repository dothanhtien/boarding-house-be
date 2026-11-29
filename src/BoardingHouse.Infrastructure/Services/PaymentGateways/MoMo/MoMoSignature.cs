using System.Security.Cryptography;
using System.Text;

namespace BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

public static class MoMoSignature
{
    public const string SignatureField = "signature";
    public const string AccessKeyField = "accessKey";

    // Fixed order from MoMo's docs, not sorted by the code: each API lists the fields it signs
    public static readonly IReadOnlyList<string> CreateFields =
    [
        "accessKey", "amount", "extraData", "ipnUrl", "orderId", "orderInfo", "partnerCode", "redirectUrl", "requestId",
        "requestType"
    ];

    public static readonly IReadOnlyList<string> ResultFields =
    [
        "accessKey", "amount", "extraData", "message", "orderId", "orderInfo", "orderType", "partnerCode", "payType",
        "requestId", "responseTime", "resultCode", "transId"
    ];

    // Raw values, no URL encoding. The access key is never in the bodies MoMo sends: it comes from the credentials.
    public static string BuildData(
        IReadOnlyList<string> fieldOrder, IReadOnlyDictionary<string, string> fields, string accessKey) =>
        string.Join('&', fieldOrder.Select(name =>
            $"{name}={(name == AccessKeyField ? accessKey : fields.GetValueOrDefault(name, ""))}"));

    public static string Sign(string data, string secretKey) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secretKey), Encoding.UTF8.GetBytes(data)));

    public static bool Verify(IReadOnlyDictionary<string, string> fields, string accessKey, string secretKey)
    {
        if (!fields.TryGetValue(SignatureField, out var received) || string.IsNullOrEmpty(received))
        {
            return false;
        }

        var expected = Sign(BuildData(ResultFields, fields, accessKey), secretKey);

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(received.ToLowerInvariant()));
    }
}
