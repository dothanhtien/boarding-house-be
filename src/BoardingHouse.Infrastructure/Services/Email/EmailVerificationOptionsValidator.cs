using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class EmailVerificationOptionsValidator(IOptions<AuthOptions> authOptions, IOptions<EmailOptions> emailOptions)
    : IValidateOptions<EmailVerificationOptions>
{
    public const string EmailDisabledMessage =
        "Auth:RequireEmailVerification needs Email:Mode DryRun or Smtp: nobody could verify, so nobody could log in";
    public const string LinkUrlMessage =
        "EmailVerification:LinkUrl must be an absolute https URL (http only on localhost) when Email:Mode is not Disabled";
    public const string LimitsMessage = "EmailVerification:Limits must be positive";
    public const string RetentionMessage = "EmailVerification:UnverifiedAccountRetention must be at least one day";

    public ValidateOptionsResult Validate(string? name, EmailVerificationOptions options)
    {
        var failures = new List<string>();
        var mode = emailOptions.Value.Mode;

        if (authOptions.Value.RequireEmailVerification && mode == EmailMode.Disabled)
        {
            failures.Add(EmailDisabledMessage);
        }

        if (mode != EmailMode.Disabled && !IsLinkUrl(options.LinkUrl))
        {
            failures.Add(LinkUrlMessage);
        }

        var limits = options.Limits;
        if (limits.ResendCooldown <= TimeSpan.Zero || limits.DailyPerEmail < 1 || limits.HourlyPerIp < 1)
        {
            failures.Add(LimitsMessage);
        }

        if (options.UnverifiedAccountRetention < TimeSpan.FromDays(1))
        {
            failures.Add(RetentionMessage);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsLinkUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        && string.IsNullOrEmpty(uri.Fragment);
}
