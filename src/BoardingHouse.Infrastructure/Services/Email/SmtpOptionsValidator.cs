using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class SmtpOptionsValidator(IOptions<EmailOptions> emailOptions) : IValidateOptions<SmtpOptions>
{
    public const string HostMissingMessage = "Email:Smtp:Host is required when Email:Mode is Smtp";
    public const string PortMessage = "Email:Smtp:Port must be between 1 and 65535";
    public const string PasswordMissingMessage = "Email:Smtp:Password is required when Email:Smtp:Username is set";

    public ValidateOptionsResult Validate(string? name, SmtpOptions options)
    {
        if (emailOptions.Value.Mode != EmailMode.Smtp)
        {
            return ValidateOptionsResult.Skip;
        }

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Host))
        {
            failures.Add(HostMissingMessage);
        }

        if (options.Port is < 1 or > 65535)
        {
            failures.Add(PortMessage);
        }

        if (options.Authenticates && string.IsNullOrEmpty(options.Password))
        {
            failures.Add(PasswordMissingMessage);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
