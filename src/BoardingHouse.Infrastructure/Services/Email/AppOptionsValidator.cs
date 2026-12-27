using Microsoft.Extensions.Options;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class AppOptionsValidator(IOptions<EmailOptions> emailOptions) : IValidateOptions<AppOptions>
{
    public const string PortalBaseUrlMessage =
        "App:PortalBaseUrl must be an absolute https URL (http only on localhost) when Email:Mode is not Disabled";

    public ValidateOptionsResult Validate(string? name, AppOptions options) =>
        emailOptions.Value.Mode == EmailMode.Disabled || FrontendLinkUrl.IsValid(options.PortalBaseUrl)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(PortalBaseUrlMessage);
}
