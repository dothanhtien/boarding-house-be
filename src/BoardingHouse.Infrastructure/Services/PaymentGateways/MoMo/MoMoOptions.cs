using System.ComponentModel.DataAnnotations;

namespace BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

public class MoMoOptions
{
    public const string SectionName = "MoMo";
    public const string BaseUrlMustBeHttpsMessage = "MoMo:BaseUrl must be an absolute https URL";
    public const string UnknownRequestTypeMessage =
        "MoMo:RequestType must be captureWallet, payWithATM, payWithCC or payWithMethod";

    public static readonly IReadOnlySet<string> RequestTypes =
        new HashSet<string>(StringComparer.Ordinal) { "captureWallet", "payWithATM", "payWithCC", "payWithMethod" };

    public bool HasHttpsBaseUrl =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public bool HasKnownRequestType => RequestTypes.Contains(RequestType);

    [Required, Url]
    public string BaseUrl { get; init; } = "";

    [Required, Url]
    public string RedirectUrl { get; init; } = "";

    [Required, Url]
    public string IpnUrl { get; init; } = "";

    [Required]
    public string Lang { get; init; } = "vi";

    [Required]
    public string RequestType { get; init; } = "payWithMethod";
}
