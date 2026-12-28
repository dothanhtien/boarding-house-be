using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class SmtpOptionsValidatorTests
{
    private static ValidateOptionsResult Validate(SmtpOptions smtp, EmailMode mode = EmailMode.Smtp) =>
        new SmtpOptionsValidator(Options.Create(new EmailOptions { Mode = mode })).Validate(null, smtp);

    [Theory]
    [InlineData(EmailMode.Disabled)]
    [InlineData(EmailMode.DryRun)]
    public void NotSmtp_IsNotChecked(EmailMode mode) => Assert.True(Validate(new SmtpOptions(), mode).Skipped);

    [Fact]
    public void WithoutLogin_Succeeds() =>
        Assert.True(Validate(new SmtpOptions { Host = "smtp.example.com", Port = 25, Security = SmtpSecurity.None }).Succeeded);

    [Fact]
    public void Smtp_WithoutHost_Fails() =>
        Assert.Contains(SmtpOptionsValidator.HostMissingMessage, Validate(new SmtpOptions()).Failures!);

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void Smtp_WithInvalidPort_Fails(int port) =>
        Assert.Contains(SmtpOptionsValidator.PortMessage, Validate(new SmtpOptions { Host = "smtp.gmail.com", Port = port }).Failures!);

    [Fact]
    public void Username_WithoutPassword_Fails() =>
        Assert.Contains(SmtpOptionsValidator.PasswordMissingMessage,
            Validate(new SmtpOptions { Host = "smtp.gmail.com", Username = "sender@gmail.com" }).Failures!);
}
