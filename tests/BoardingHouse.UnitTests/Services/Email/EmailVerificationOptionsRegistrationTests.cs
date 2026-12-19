using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Infrastructure;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

// The rules AddInfrastructure attaches to EmailVerificationOptions; ValidateOnStart runs the same ones when the API starts
public class EmailVerificationOptionsRegistrationTests
{
    private static EmailVerificationOptions Resolve(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(environment.Object);
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<EmailVerificationOptions>>().Value;
    }

    [Fact]
    public void Defaults_RequireVerificationWithEmailDisabled_AreRejected()
    {
        var ex = Assert.Throws<OptionsValidationException>(() => Resolve([]));

        Assert.Contains(EmailVerificationOptionsValidator.EmailDisabledMessage, ex.Failures);
    }

    [Fact]
    public void SendingWithoutALink_IsRejected()
    {
        var ex = Assert.Throws<OptionsValidationException>(() => Resolve(new()
        {
            ["Email:Mode"] = "Smtp",
            ["Email:From"] = "no-reply@example.com",
            ["Email:Smtp:Host"] = "smtp.example.com"
        }));

        Assert.Contains(EmailVerificationOptionsValidator.LinkUrlMessage, ex.Failures);
    }

    [Fact]
    public void ConfiguredSmtpAndLink_AreBound()
    {
        var options = Resolve(new()
        {
            ["Email:Mode"] = "Smtp",
            ["Email:From"] = "no-reply@example.com",
            ["Email:Smtp:Host"] = "smtp.example.com",
            ["EmailVerification:LinkUrl"] = "https://app.example.com/verify-email",
            ["EmailVerification:Limits:ResendCooldown"] = "00:02:00"
        });

        Assert.Equal("https://app.example.com/verify-email", options.LinkUrl);
        Assert.Equal(TimeSpan.FromMinutes(2), options.Limits.ResendCooldown);
        Assert.Equal(5, options.Limits.DailyPerEmail);
    }
}
