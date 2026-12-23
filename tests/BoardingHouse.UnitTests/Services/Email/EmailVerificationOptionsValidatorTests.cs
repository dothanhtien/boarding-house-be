using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class EmailVerificationOptionsValidatorTests
{
    private static IEnumerable<string> Failures(
        EmailVerificationOptions options, EmailMode mode = EmailMode.Smtp, bool requireVerification = true)
    {
        var result = new EmailVerificationOptionsValidator(
                Options.Create(new AuthOptions { RequireEmailVerification = requireVerification }),
                Options.Create(new EmailOptions { Mode = mode }))
            .Validate(null, options);
        return result.Failed ? result.Failures : [];
    }

    [Theory]
    [InlineData("https://app.example.com/verify-email")]
    [InlineData("http://localhost:3000/verify-email")]
    [InlineData("http://127.0.0.1:3000/verify-email")]
    public void ValidLinkUrl_Passes(string linkUrl) =>
        Assert.Empty(Failures(new EmailVerificationOptions { LinkUrl = linkUrl }));

    [Theory]
    [InlineData("")]
    [InlineData("/verify-email")]
    [InlineData("http://app.example.com/verify-email")]
    [InlineData("https://app.example.com/#/verify-email")]
    public void InvalidLinkUrl_Fails(string linkUrl) =>
        Assert.Contains(EmailVerificationOptionsValidator.LinkUrlMessage,
            Failures(new EmailVerificationOptions { LinkUrl = linkUrl }));

    [Fact]
    public void RequiredVerification_WithEmailDisabled_Fails() =>
        Assert.Contains(EmailVerificationOptionsValidator.EmailDisabledMessage,
            Failures(new EmailVerificationOptions(), EmailMode.Disabled));

    [Fact]
    public void NoVerificationAndNoEmail_NeedsNoLink() =>
        Assert.Empty(Failures(new EmailVerificationOptions(), EmailMode.Disabled, requireVerification: false));

    [Fact]
    public void DryRun_CountsAsSending() =>
        Assert.Contains(EmailVerificationOptionsValidator.LinkUrlMessage,
            Failures(new EmailVerificationOptions(), EmailMode.DryRun));

    [Fact]
    public void NonPositiveLimits_Fail() =>
        Assert.Contains(EmailVerificationOptionsValidator.LimitsMessage, Failures(new EmailVerificationOptions
        {
            LinkUrl = "https://app.example.com/verify-email",
            Limits = new EmailLinkLimits { DailyPerEmail = 0 }
        }));

    [Fact]
    public void RetentionUnderADay_Fails() =>
        Assert.Contains(EmailVerificationOptionsValidator.RetentionMessage, Failures(new EmailVerificationOptions
        {
            LinkUrl = "https://app.example.com/verify-email",
            UnverifiedAccountRetention = TimeSpan.FromHours(12)
        }));
}
