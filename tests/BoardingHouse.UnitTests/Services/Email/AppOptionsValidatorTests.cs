using Microsoft.Extensions.Options;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class AppOptionsValidatorTests
{
    [Theory]
    [InlineData("https://app.example.com", EmailMode.Smtp, true)]
    [InlineData("http://localhost:3000", EmailMode.DryRun, true)]
    [InlineData("", EmailMode.Disabled, true)]
    [InlineData("", EmailMode.DryRun, false)]
    [InlineData("http://app.example.com", EmailMode.Smtp, false)]
    [InlineData("https://app.example.com/?lang=vi", EmailMode.Smtp, false)]
    public void Validate_NeedsAPortalUrlUnlessEmailIsOff(string portalBaseUrl, EmailMode mode, bool isValid) =>
        Assert.Equal(isValid, new AppOptionsValidator(Options.Create(new EmailOptions { Mode = mode }))
            .Validate(null, new AppOptions { PortalBaseUrl = portalBaseUrl }).Succeeded);
}
