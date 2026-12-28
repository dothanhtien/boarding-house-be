using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.PasswordReset;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class PasswordResetOptionsValidator(IOptions<EmailOptions> emailOptions) : IValidateOptions<PasswordResetOptions>
{
    public const string LinkUrlMessage =
        "PasswordReset:LinkUrl must be an absolute https URL (http only on localhost) when Email:Mode is not Disabled";
    public const string LimitsMessage = "PasswordReset:Limits must be positive";

    public ValidateOptionsResult Validate(string? name, PasswordResetOptions options)
    {
        var failures = new List<string>();

        if (emailOptions.Value.Mode != EmailMode.Disabled && !FrontendLinkUrl.IsValid(options.LinkUrl))
        {
            failures.Add(LinkUrlMessage);
        }

        var limits = options.Limits;
        if (limits.ResendCooldown <= TimeSpan.Zero || limits.DailyPerEmail < 1 || limits.HourlyPerIp < 1)
        {
            failures.Add(LimitsMessage);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
