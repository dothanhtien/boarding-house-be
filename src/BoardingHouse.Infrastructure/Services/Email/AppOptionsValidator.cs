using Microsoft.Extensions.Options;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class AppOptionsValidator(IOptions<EmailOptions> emailOptions) : IValidateOptions<AppOptions>
{
    public const string PortalBaseUrlMessage =
        "App:PortalBaseUrl must be an absolute https URL (http only on localhost) without a query when Email:Mode is not Disabled";

    public ValidateOptionsResult Validate(string? name, AppOptions options) =>
        emailOptions.Value.Mode == EmailMode.Disabled || IsValid(options.PortalBaseUrl)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(PortalBaseUrlMessage);

    // Paths are appended to it, so unlike the other links it cannot have a query
    private static bool IsValid(string url) => FrontendLinkUrl.IsValid(url) && !url.Contains('?');
}
