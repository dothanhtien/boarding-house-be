using System.Net.Mail;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class EmailOptionsValidator(IHostEnvironment environment) : IValidateOptions<EmailOptions>
{
    public const string FromMissingMessage = "Email:From must be an email address when Email:Mode is not Disabled";
    public const string RedirectInvalidMessage = "Email:RedirectAllTo must be an email address";
    public const string DryRunInProductionMessage = "Email:Mode cannot be DryRun in Production";
    public const string RedirectInProductionMessage = "Email:RedirectAllTo cannot be set in Production";

    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        var failures = new List<string>();

        if (options.Mode != EmailMode.Disabled && !IsEmailAddress(options.From))
        {
            failures.Add(FromMissingMessage);
        }

        if (options.IsRedirecting && !IsEmailAddress(options.RedirectAllTo))
        {
            failures.Add(RedirectInvalidMessage);
        }

        if (environment.IsProduction())
        {
            if (options.Mode == EmailMode.DryRun)
            {
                failures.Add(DryRunInProductionMessage);
            }

            if (options.IsRedirecting)
            {
                failures.Add(RedirectInProductionMessage);
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsEmailAddress(string? value) =>
        MailAddress.TryCreate(value, out var address) && address.Address == value;
}
