using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

// Logs once at startup what Email:Mode will do with real mail; the hard rules are in EmailOptionsValidator.
public sealed class EmailConfigurationCheck(
    IOptions<EmailOptions> emailOptions,
    IOptions<SmtpOptions> smtpOptions,
    IHostEnvironment environment,
    ILogger<EmailConfigurationCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var email = emailOptions.Value;
        var smtp = smtpOptions.Value;

        logger.LogInformation(
            "Email mode {Mode}{Redirect}", email.Mode, email.IsRedirecting ? " (redirected to one inbox)" : "");

        // An authenticated SMTP server is a real provider: outside Production, test data would then mail real people
        if (!environment.IsProduction() && email.Mode == EmailMode.Smtp && smtp.Authenticates && !email.IsRedirecting)
        {
            logger.LogWarning(
                "Email:Mode is Smtp through {Host} in {Environment} without Email:RedirectAllTo: mails go to their real recipients",
                smtp.Host, environment.EnvironmentName);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
