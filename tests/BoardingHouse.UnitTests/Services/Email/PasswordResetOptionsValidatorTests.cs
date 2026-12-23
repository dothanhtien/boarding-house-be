using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.PasswordReset;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class PasswordResetOptionsValidatorTests
{
    private static IEnumerable<string> Failures(PasswordResetOptions options, EmailMode mode = EmailMode.Smtp) =>
        new PasswordResetOptionsValidator(Options.Create(new EmailOptions { Mode = mode }))
            .Validate(null, options).Failures ?? [];

    [Theory]
    [InlineData("https://app.example.com/reset-password")]
    [InlineData("http://localhost:3000/reset-password")]
    public void ValidLinkUrl_Passes(string linkUrl) =>
        Assert.Empty(Failures(new PasswordResetOptions { LinkUrl = linkUrl }));

    [Theory]
    [InlineData("")]
    [InlineData("http://app.example.com/reset-password")]
    [InlineData("https://app.example.com/#/reset-password")]
    public void InvalidLinkUrl_Fails(string linkUrl) =>
        Assert.Contains(PasswordResetOptionsValidator.LinkUrlMessage, Failures(new PasswordResetOptions { LinkUrl = linkUrl }));

    [Fact]
    public void NoLinkUrl_WithEmailDisabled_Passes() =>
        Assert.Empty(Failures(new PasswordResetOptions(), EmailMode.Disabled));

    [Fact]
    public void NonPositiveLimits_Fail() =>
        Assert.Contains(PasswordResetOptionsValidator.LimitsMessage, Failures(new PasswordResetOptions
        {
            LinkUrl = "https://app.example.com/reset-password",
            Limits = new EmailLinkLimits { HourlyPerIp = 0 }
        }));
}
