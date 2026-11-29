using System.ComponentModel.DataAnnotations;

namespace BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

public class MoMoOptions
{
    public const string SectionName = "MoMo";
    public const string BaseUrlMustBeHttpsMessage = "MoMo:BaseUrl must be an absolute https URL";

    public bool HasHttpsBaseUrl =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    [Required, Url]
    public string BaseUrl { get; init; } = "";

    [Required, Url]
    public string RedirectUrl { get; init; } = "";

    [Required, Url]
    public string IpnUrl { get; init; } = "";

    [Required]
    public string Lang { get; init; } = "vi";
}
