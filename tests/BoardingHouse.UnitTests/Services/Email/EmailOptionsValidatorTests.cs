using Microsoft.Extensions.Hosting;
using Moq;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class EmailOptionsValidatorTests
{
    private static IEnumerable<string> Failures(EmailOptions options, string environment = "Development")
    {
        var host = new Mock<IHostEnvironment>();
        host.SetupGet(h => h.EnvironmentName).Returns(environment);

        var result = new EmailOptionsValidator(host.Object).Validate(null, options);
        return result.Failed ? result.Failures : [];
    }

    [Fact]
    public void Disabled_NeedsNothing() => Assert.Empty(Failures(new EmailOptions { Mode = EmailMode.Disabled }));

    [Theory]
    [InlineData(EmailMode.DryRun, "")]
    [InlineData(EmailMode.Smtp, "")]
    [InlineData(EmailMode.Smtp, "not-an-email")]
    [InlineData(EmailMode.Smtp, "Boarding House <no-reply@example.com>")]
    public void SendingMode_WithoutAFromAddress_Fails(EmailMode mode, string from) =>
        Assert.Contains(EmailOptionsValidator.FromMissingMessage, Failures(new EmailOptions { Mode = mode, From = from }));

    [Fact]
    public void RedirectAllTo_MustBeAnEmailAddress() =>
        Assert.Contains(EmailOptionsValidator.RedirectInvalidMessage, Failures(new EmailOptions
        {
            Mode = EmailMode.Smtp, From = "no-reply@example.com", RedirectAllTo = "developer"
        }));

    [Fact]
    public void EmptyRedirectAllTo_IsOff() =>
        Assert.Empty(Failures(new EmailOptions { Mode = EmailMode.Smtp, From = "no-reply@example.com", RedirectAllTo = "" }));

    [Fact]
    public void Development_AllowsDryRunAndRedirect() =>
        Assert.Empty(Failures(new EmailOptions
        {
            Mode = EmailMode.DryRun, From = "no-reply@example.com", RedirectAllTo = "developer@example.com"
        }));

    [Fact]
    public void Production_RefusesDryRun() =>
        Assert.Contains(EmailOptionsValidator.DryRunInProductionMessage, Failures(
            new EmailOptions { Mode = EmailMode.DryRun, From = "no-reply@example.com" }, "Production"));

    [Fact]
    public void Production_RefusesRedirectAllTo() =>
        Assert.Contains(EmailOptionsValidator.RedirectInProductionMessage, Failures(new EmailOptions
        {
            Mode = EmailMode.Smtp, From = "no-reply@example.com", RedirectAllTo = "developer@example.com"
        }, "Production"));
}
